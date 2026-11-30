import Foundation
import Testing

@testable import LifeTrackerClient

private actor JournalStub: AssessmentServicing, JournalServicing {
    var commands: [DesktopCommand] = []
    var cursors: [String?] = []
    let failFirst: Bool
    let enabled: Bool
    let rejection: Int?
    let invalidReceipt: Bool
    init(failFirst: Bool = false, enabled: Bool = true, rejection: Int? = nil, invalidReceipt: Bool = false) {
        self.failFirst = failFirst
        self.enabled = enabled
        self.rejection = rejection
        self.invalidReceipt = invalidReceipt
    }
    func submit(_ command: DesktopCommand) async throws -> AssessmentReceipt {
        commands.append(command)
        if let rejection { throw LocalAPIError.rejected(rejection, "SYNTHETIC_REJECTION") }
        if failFirst && commands.count == 1 { throw URLError(.networkConnectionLost) }
        return AssessmentReceipt(commandId: invalidReceipt ? UUID() : command.id, status: "completed")
    }
    func history(cursor: String?) async throws -> AssessmentPage { AssessmentPage(items: [], nextCursor: nil) }
    func journalTextAvailable() async throws -> Bool { enabled }
    func journalMessages(cursor: String?) async throws -> JournalMessagePage {
        cursors.append(cursor)
        return JournalMessagePage(items: [], nextCursor: cursor == nil ? "synthetic+/cursor" : nil)
    }
}

struct JournalTests {
    private func root() throws -> URL {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        return root
    }
    private func client() throws -> LocalAPIClient {
        try LocalAPIClient(baseURL: #require(URL(string: "http://127.0.0.1:17841/api/v1")), ownerToken: "synthetic")
    }

    @Test func journalCommandUsesScalarLimitExactTextAndStableRequestIdentity() throws {
        let text = "  Синтетическая запись\n😀 "
        let command = try DesktopCommand.journalText(text)
        let request = try client().mutationRequest(command)
        #expect(request == (try client().mutationRequest(command)))
        #expect(request.url?.path == "/api/v1/messages")
        let bytes = try #require(request.httpBody)
        let body = try #require(JSONSerialization.jsonObject(with: bytes) as? [String: Any])
        #expect(Set(body.keys) == ["text"])
        #expect(body["text"] as? String == text)
        #expect(command.diaryText == text)
        #expect(request.value(forHTTPHeaderField: "Idempotency-Key") == command.id.uuidString)
        _ = try DesktopCommand.journalText(String(repeating: "😀", count: 20000))
        #expect(throws: LocalAPIError.self) { try DesktopCommand.journalText(String(repeating: "😀", count: 20001)) }
        #expect(throws: LocalAPIError.self) { try DesktopCommand.journalText(" \n ") }
    }

    @Test func persistedDiaryUsesVersionedEnvelopeAndLegacyAssessmentsRemainReadable() throws {
        struct LegacyCommand: Decodable {
            let id: UUID
            let path: String
            let method: String
            let body: Data
        }
        let diary = try DesktopCommand.journalText("Synthetic versioned outbox.")
        let bytes = try JSONEncoder().encode(diary)
        let restored = try JSONDecoder().decode(DesktopCommand.self, from: bytes)
        #expect(restored.id == diary.id && restored.body == diary.body && restored.isDiary)
        #expect(throws: (any Error).self) { try JSONDecoder().decode(LegacyCommand.self, from: bytes) }
        let assessment = try DesktopCommand.record(
            observedAt: .now, values: [.init(metric: .mood, score: 7)], comment: "")
        let oldBytes = try JSONEncoder().encode(assessment)
        #expect(try JSONDecoder().decode(LegacyCommand.self, from: oldBytes).path == "assessments")
        #expect(try JSONDecoder().decode(DesktopCommand.self, from: oldBytes).id == assessment.id)
    }

    @Test func feedCursorAndFractionalTimestampsDecodeWithoutLocalInference() throws {
        let request = try client().journalMessagesRequest(cursor: "a+/= &?")
        let url = try #require(request.url)
        let components = try #require(URLComponents(url: url, resolvingAgainstBaseURL: false))
        #expect(components.queryItems?.last?.value == "a+/= &?")
        #expect(components.queryItems?.first?.value == "25")
        let page = try StateJSON.decoder().decode(
            JournalMessagePage.self,
            from: Data(
                """
                {"items":[{"id":"11111111-1111-4111-8111-111111111111","conversation_id":"22222222-2222-4222-8222-222222222222","revision":2,"role":"owner","text":"Synthetic source","recorded_at":"2026-01-15T12:00:00.1234567Z"}],"next_cursor":null}
                """.utf8))
        #expect(page.items[0].revision == 2 && page.items[0].text == "Synthetic source")
        #expect(page.nextCursor == nil)
    }

    @Test @MainActor func lostResponseRestoresDiaryDraftAndBlocksOtherMutationUntilReplay() async throws {
        let root = try root()
        defer { try? FileManager.default.removeItem(at: root) }
        let service = JournalStub(failFirst: true)
        var state: AssessmentWorkspace? = try AssessmentWorkspace(
            service: service, journal: FilePendingAssessmentJournal(runtimeRoot: root))
        var diary: JournalWorkspace? = JournalWorkspace(service: service, delivery: state!.delivery)
        await diary!.load()
        diary!.draft = "Synthetic durable diary."
        await diary!.send()
        let commandId = try #require(state?.pending?.id)
        #expect(state?.pending?.isDiary == true && diary?.draft == "Synthetic durable diary.")
        await state!.save(try .record(observedAt: .now, values: [.init(metric: .energy, score: 7)], comment: ""))
        #expect(await service.commands.count == 1)
        diary = nil
        state = nil
        let restarted = try AssessmentWorkspace(
            service: service, journal: FilePendingAssessmentJournal(runtimeRoot: root))
        let restored = JournalWorkspace(service: service, delivery: restarted.delivery)
        #expect(restored.draft == "Synthetic durable diary.")
        #expect(restarted.pending?.id == commandId)
        await restored.load()
        await restored.retry()
        #expect(restored.draft.isEmpty && restarted.pending == nil)
        let commands = await service.commands
        #expect(commands.count == 2 && commands[0].id == commands[1].id && commands[0].body == commands[1].body)
    }

    @Test @MainActor func replayFromCharacterTabCannotLeaveAnAlreadySavedDiaryDraft() async throws {
        let root = try root()
        defer { try? FileManager.default.removeItem(at: root) }
        let service = JournalStub(failFirst: true)
        let state = try AssessmentWorkspace(service: service, journal: FilePendingAssessmentJournal(runtimeRoot: root))
        let diary = JournalWorkspace(service: service, delivery: state.delivery)
        await diary.load()
        diary.draft = "Synthetic shared replay."
        await diary.send()
        await state.retrySave()
        #expect(state.pending == nil)
        await diary.send()  // Opening the tab is not required to reconcile the acknowledged draft.
        #expect(diary.draft.isEmpty)
        #expect(await service.commands.count == 2)
    }

    @Test @MainActor func explicitRejectionKeepsEditableDraftWhileUnavailableServiceCannotSend() async throws {
        let root = try root()
        defer { try? FileManager.default.removeItem(at: root) }
        let rejected = JournalStub(rejection: 422)
        let state = try AssessmentWorkspace(service: rejected, journal: FilePendingAssessmentJournal(runtimeRoot: root))
        let diary = JournalWorkspace(service: rejected, delivery: state.delivery)
        await diary.load()
        diary.draft = "Synthetic rejected draft."
        await diary.send()
        #expect(diary.draft == "Synthetic rejected draft." && state.pending == nil && state.saveError != nil)
        let unavailable = JournalStub(enabled: false)
        let disabled = JournalWorkspace(service: unavailable, delivery: state.delivery)
        await disabled.load()
        disabled.draft = "Synthetic unavailable draft."
        await disabled.send()
        #expect(disabled.available == false && !disabled.canSend)
        #expect(await unavailable.commands.isEmpty)
    }

    @Test @MainActor func authenticationFailureAndInvalidReceiptRetainDelivery() async throws {
        for service in [JournalStub(rejection: 401), JournalStub(invalidReceipt: true)] {
            let root = try root()
            defer { try? FileManager.default.removeItem(at: root) }
            let state = try AssessmentWorkspace(
                service: service, journal: FilePendingAssessmentJournal(runtimeRoot: root))
            let diary = JournalWorkspace(service: service, delivery: state.delivery)
            await diary.load()
            diary.draft = "Synthetic retained draft."
            await diary.send()
            #expect(
                state.pending?.isDiary == true && state.savedCount == 0 && diary.draft == "Synthetic retained draft.")
        }
    }

    @Test @MainActor func backupPauseCoversDiaryAndPaginationStopsAndResets() async throws {
        let root = try root()
        defer { try? FileManager.default.removeItem(at: root) }
        let service = JournalStub()
        let state = try AssessmentWorkspace(service: service, journal: FilePendingAssessmentJournal(runtimeRoot: root))
        let diary = JournalWorkspace(service: service, delivery: state.delivery)
        await diary.load()
        await diary.load(reset: false)
        await diary.load(reset: false)
        #expect(await service.cursors == [nil, "synthetic+/cursor"])
        try state.beginBackupPause()
        diary.draft = "Synthetic paused text."
        #expect(!diary.canSend)
        await diary.send()
        await diary.load()
        #expect(await service.commands.isEmpty)
        try state.endBackupPause()
        await diary.send()
        #expect(state.savedCount == 1 && diary.draft.isEmpty)
        #expect(await service.cursors == [nil, "synthetic+/cursor", nil])
    }
}
