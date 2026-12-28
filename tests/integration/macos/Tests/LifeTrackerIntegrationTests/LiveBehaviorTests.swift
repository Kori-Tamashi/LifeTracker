import Foundation
import Testing

@testable import LifeTrackerClient
@testable import LifeTrackerInfrastructure
@testable import LifeTrackerPresentation

struct LiveBehaviorTests {
    @Test(.enabled(if: ProcessInfo.processInfo.environment["LIFETRACKER_INTEGRATION_URL"] != nil))
    @MainActor func confirmsCorrectsAndReconfirmsEvidenceThroughRealHostAndFileOutbox() async throws {
        let environment = ProcessInfo.processInfo.environment
        let address = try #require(environment["LIFETRACKER_INTEGRATION_URL"])
        let root = URL(fileURLWithPath: try #require(environment["LIFETRACKER_INTEGRATION_ROOT"]))
        let token = try String(contentsOf: root.appendingPathComponent("owner.credential"), encoding: .utf8)
        let client = try LocalAPIClient(baseURL: #require(URL(string: address)), ownerToken: token)
        let outbox = root.appendingPathComponent("synthetic-behavior-client")
        try FileManager.default.createDirectory(at: outbox, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: outbox) }
        let delivery = try PendingDelivery(service: client, journal: FilePendingAssessmentJournal(runtimeRoot: outbox))
        let diary = JournalWorkspace(
            service: client, delivery: delivery, transcriptionStore: nil, pendingTranscription: nil,
            behaviorService: client)
        await diary.load()
        #expect(diary.behaviorAvailable)
        let text = "Синтетический источник наблюдения \(UUID())."
        _ = try await client.submit(.journalText(text))
        let source = try #require(try await client.journalMessages().items.first { $0.text == text })
        let workspace = try #require(diary.behavior)
        await workspace.begin(source)
        workspace.title = "Синтетическое наблюдение \(UUID())"
        workspace.eventDescription = "Событие"
        #expect(workspace.canSubmit)
        await workspace.submit()
        #expect(workspace.error == nil && delivery.pending == nil)
        let summary = try #require(workspace.patterns.first { $0.title == workspace.title })
        await workspace.select(summary.id)
        let initial = try #require(workspace.selected)
        #expect(initial.assessment.independentEpisodes == 1)
        let evidence = try #require(initial.evidence.first)
        #expect(evidence.quote == text && !evidence.isStale)
        let correction = try DesktopCommand.correctJournalMessage(
            JournalEditTarget(id: source.id, revision: 1, originalText: text),
            text: "Уточнённый синтетический источник.")
        _ = try await client.submit(correction)
        await workspace.refresh()
        let stale = try #require(workspace.selected)
        #expect(stale.evidence.first?.isStale == true && stale.assessment.independentEpisodes == 0)
        await workspace.beginEditing(try #require(stale.evidence.first), in: stale)
        #expect(workspace.quote == "Уточнённый синтетический источник.")
        await workspace.submit()
        let current = try #require(workspace.selected)
        #expect(current.revision == 2 && current.assessment.independentEpisodes == 1)
        #expect(current.evidence.first?.extractionId == evidence.extractionId)
        #expect(current.evidence.first?.messageRevision == 2 && current.evidence.first?.isStale == false)
        await workspace.showSource(try #require(current.evidence.first))
        #expect(workspace.sourceToShow?.revision == 2)
    }
}
