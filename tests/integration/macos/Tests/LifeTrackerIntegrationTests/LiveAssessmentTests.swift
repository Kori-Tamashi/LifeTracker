import Foundation
import Testing

@testable import LifeTrackerClient
@testable import LifeTrackerDomain
@testable import LifeTrackerInfrastructure
@testable import LifeTrackerPresentation

struct LiveAssessmentTests {
    @Test(.enabled(if: ProcessInfo.processInfo.environment["LIFETRACKER_INTEGRATION_URL"] != nil))
    @MainActor func recordRetryHistoryCorrectionAgainstRealHost() async throws {
        let environment = ProcessInfo.processInfo.environment
        let address = try #require(environment["LIFETRACKER_INTEGRATION_URL"])
        let root = URL(fileURLWithPath: try #require(environment["LIFETRACKER_INTEGRATION_ROOT"]))
        let token = try String(contentsOf: root.appendingPathComponent("owner.credential"), encoding: .utf8)
        let client = try LocalAPIClient(baseURL: #require(URL(string: address)), ownerToken: token)
        let workspace = try AssessmentWorkspace(
            service: client, journal: FilePendingAssessmentJournal(runtimeRoot: root))
        let initial = try await client.currentState()
        #expect(initial.balance == nil)
        let command = try AssessmentCommand.record(
            observedAt: .now,
            values: [
                .init(metric: .energy, score: 8), .init(metric: .mood, score: 7.5),
                .init(metric: .anxiety, score: 2), .init(metric: .physicalWellbeing, score: 9),
            ], comment: "Synthetic integration")
        await workspace.save(command)
        #expect(workspace.savedCount == 1)
        #expect(workspace.saveError == nil)
        _ = try await client.submit(command)
        let recorded = try await client.currentState()
        #expect(recorded.balance == 7.5)
        let page = try await client.history()
        #expect(page.items.count == 4)
        let energy = try #require(page.items.first { $0.metric == .energy })
        let correction = try AssessmentCommand.revise(
            energy, observedAt: energy.observedAt, score: 6, reason: "Synthetic correction")
        await workspace.save(correction)
        #expect(workspace.savedCount == 2)
        let corrected = try await client.currentState()
        #expect(corrected.balance == 6)
        let conflict = try AssessmentCommand.revise(
            energy, observedAt: energy.observedAt, score: 5, reason: "Stale synthetic edit")
        await workspace.save(conflict)
        #expect(workspace.savedCount == 2)
        #expect(workspace.saveError?.contains("уже изменена") == true)
        let history = try await client.history()
        #expect(history.items.first { $0.id == energy.id }?.revision == 2)
        #expect(history.items.count == 4)
    }
}

extension LiveAssessmentTests {
    @Test(.enabled(if: ProcessInfo.processInfo.environment["LIFETRACKER_INTEGRATION_URL"] != nil))
    @MainActor func diaryTextSaveReadAndReplayAgainstRealHost() async throws {
        let environment = ProcessInfo.processInfo.environment
        let address = try #require(environment["LIFETRACKER_INTEGRATION_URL"])
        let root = URL(fileURLWithPath: try #require(environment["LIFETRACKER_INTEGRATION_ROOT"]))
        let token = try String(contentsOf: root.appendingPathComponent("owner.credential"), encoding: .utf8)
        let client = try LocalAPIClient(baseURL: #require(URL(string: address)), ownerToken: token)
        // The journal lease is deliberately isolated from the other concurrently running live test.
        let outbox = root.appendingPathComponent("synthetic-diary-client")
        try FileManager.default.createDirectory(at: outbox, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: outbox) }
        let state = try AssessmentWorkspace(service: client, journal: FilePendingAssessmentJournal(runtimeRoot: outbox))
        let diary = JournalWorkspace(service: client, delivery: state.delivery)
        await diary.load()
        #expect(diary.available == true)
        diary.draft = "Synthetic live diary: отрицание и 😀 сохраняются."
        await diary.send()
        #expect(diary.draft.isEmpty && state.pending == nil)
        let record = try #require(diary.records.first { $0.text == "Synthetic live diary: отрицание и 😀 сохраняются." })
        #expect(record.role == "owner" && record.revision == 1)
        #expect(diary.correctionAvailable)
        await diary.beginEditing(record)
        #expect(diary.editing?.revision == 1 && !diary.canSend)
        diary.draft = "Synthetic corrected live diary 😀"
        await diary.send()
        let corrected = try #require(diary.records.first { $0.id == record.id })
        #expect(corrected.revision == 2 && corrected.text == "Synthetic corrected live diary 😀")
        #expect(diary.editing == nil && diary.draft.isEmpty && state.pending == nil)
        #expect(diary.historyAvailable)
        let history = try await client.journalHistory(id: record.id, beforeRevision: nil)
        #expect(history.messageId == record.id && history.items.map(\.revision) == [2, 1])
        #expect(history.items[0].text == corrected.text && history.items[1].text == record.text)
        await diary.history.open(record.id)
        #expect(diary.history.versions.count == 2 && diary.history.error == nil)
        diary.history.close()
        let command = try DesktopCommand.journalText("Synthetic live replay.")
        _ = try await client.submit(command)
        _ = try await client.submit(command)
        let freshClient = try LocalAPIClient(baseURL: #require(URL(string: address)), ownerToken: token)
        let page = try await freshClient.journalMessages()
        #expect(page.items.filter { $0.text == "Synthetic live replay." }.count == 1)
    }
}
