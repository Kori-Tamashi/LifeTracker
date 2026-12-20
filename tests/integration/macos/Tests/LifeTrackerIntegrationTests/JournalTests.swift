import Foundation
import Testing

@testable import LifeTrackerClient
@testable import LifeTrackerDomain
@testable import LifeTrackerInfrastructure
@testable import LifeTrackerPresentation

private actor JournalStub: AssessmentServicing, JournalServicing {
    var commands: [DesktopCommand] = []
    var cursors: [String?] = []
    var transcriptionRequests: [UUID] = []
    private let transcript: String?
    let failFirst: Bool
    let enabled: Bool
    let rejection: Int?
    let invalidReceipt: Bool
    let correctionEnabled: Bool
    let source: JournalMessage?
    init(
        failFirst: Bool = false, enabled: Bool = true, rejection: Int? = nil, invalidReceipt: Bool = false,
        correctionEnabled: Bool = false, source: JournalMessage? = nil, transcript: String? = nil
    ) {
        self.failFirst = failFirst
        self.enabled = enabled
        self.rejection = rejection
        self.invalidReceipt = invalidReceipt
        self.correctionEnabled = correctionEnabled
        self.source = source
        self.transcript = transcript
    }
    func submit(_ command: DesktopCommand) async throws -> AssessmentReceipt {
        commands.append(command)
        if let rejection {
            throw LocalAPIClient.failure(
                status: rejection, code: rejection == 409 ? "REVISION_CONFLICT" : "SYNTHETIC_REJECTION")
        }
        if failFirst && commands.count == 1 { throw URLError(.networkConnectionLost) }
        return AssessmentReceipt(commandId: invalidReceipt ? UUID() : command.id, status: "completed")
    }
    func history(cursor: String?) async throws -> AssessmentPage { AssessmentPage(items: [], nextCursor: nil) }
    func journalTextAvailable() async throws -> Bool { enabled }
    func journalCorrectionAvailable() async throws -> Bool { correctionEnabled }
    func journalMessage(id: UUID) async throws -> JournalMessage {
        guard let source, source.id == id else { throw ClientFailure.invalidResponse }
        return source
    }
    func journalTranscription(id: UUID) async throws -> JournalTranscriptionJob {
        transcriptionRequests.append(id)
        var payload = ["state": "completed"]
        payload["transcript"] = transcript
        return try StateJSON.decoder().decode(JournalTranscriptionJob.self, from: JSONEncoder().encode(payload))
    }
    func journalMessages(cursor: String?) async throws -> JournalMessagePage {
        cursors.append(cursor)
        return JournalMessagePage(items: [], nextCursor: cursor == nil ? "synthetic+/cursor" : nil)
    }
}

struct JournalTests {
    private func source(revision: Int = 3) -> JournalMessage {
        JournalMessage(
            id: UUID(), conversationId: UUID(), revision: revision, role: "owner",
            text: "Synthetic current source.", recordedAt: .now, savedReply: nil)
    }

    @Test func audioUploadUsesTheSameIdentityAndPayloadOnRetry() throws {
        let client = try client()
        let id = UUID()
        let audio = Data([0x52, 0x49, 0x46, 0x46])
        let upload = client.journalAudioRequest(audio, commandID: id)
        #expect(upload == client.journalAudioRequest(audio, commandID: id))
        #expect(upload.url?.path == "/api/v1/media")
        #expect(upload.httpMethod == "POST" && upload.httpBody == audio)
        #expect(upload.value(forHTTPHeaderField: "Authorization") == "Bearer synthetic")
        #expect(upload.value(forHTTPHeaderField: "Content-Type") == "audio/wav")
        #expect(upload.value(forHTTPHeaderField: "X-Command-ID") == id.uuidString)
        #expect(upload.value(forHTTPHeaderField: "Idempotency-Key") == id.uuidString)
    }

    @Test func transcriptionStatusDecodesPendingAndCompletedWithoutARequiredTranscript() throws {
        let pending = try StateJSON.decoder().decode(
            JournalTranscriptionJob.self, from: Data(#"{"state":"retry_wait"}"#.utf8))
        let silence = try StateJSON.decoder().decode(
            JournalTranscriptionJob.self,
            from: Data(#"{"state":"completed","outcome":"no_speech","transcript":null}"#.utf8))
        let speech = try StateJSON.decoder().decode(
            JournalTranscriptionJob.self,
            from: Data(#"{"state":"completed","outcome":"transcribed","transcript":"Я уже дома."}"#.utf8))
        #expect(pending.state == "retry_wait" && pending.transcript == nil)
        #expect(silence.state == "completed" && silence.outcome == "no_speech" && silence.transcript == nil)
        #expect(speech.state == "completed" && speech.transcript == "Я уже дома.")
    }

    @Test @MainActor func recoveredTranscriptionCanBeEditedAndSavedOnce() async throws {
        let root = try root()
        defer { try? FileManager.default.removeItem(at: root) }
        let id = UUID()
        try FilePendingJournalTranscription(runtimeRoot: root).store(id)
        let store = FilePendingJournalTranscription(runtimeRoot: root)
        let service = JournalStub(transcript: "Синтетическая расшифровка.")
        let state = try AssessmentWorkspace(service: service, journal: FilePendingAssessmentJournal(runtimeRoot: root))
        let diary = JournalWorkspace(
            service: service, delivery: state.delivery,
            transcriptionStore: store, pendingTranscription: try store.load())
        await diary.load()
        #expect(diary.canRetryAudio)
        await diary.processAudio()
        #expect(diary.draft == "Синтетическая расшифровка.")
        #expect(try store.load() == nil)
        #expect(!diary.canRetryAudio)
        await diary.processAudio()
        #expect(await service.transcriptionRequests == [id])
        diary.draft = "Исправленная синтетическая расшифровка."
        await diary.send()
        await diary.send()
        let commands = await service.commands
        #expect(commands.map(\.diaryText) == ["Исправленная синтетическая расшифровка."])
        #expect(diary.draft.isEmpty)
    }

    @Test @MainActor func recoveredSilentRecordingKeepsTheExistingDraft() async throws {
        let root = try root()
        defer { try? FileManager.default.removeItem(at: root) }
        let store = FilePendingJournalTranscription(runtimeRoot: root)
        let id = UUID()
        try store.store(id)
        let service = JournalStub()
        let state = try AssessmentWorkspace(service: service, journal: FilePendingAssessmentJournal(runtimeRoot: root))
        let diary = JournalWorkspace(
            service: service, delivery: state.delivery,
            transcriptionStore: store, pendingTranscription: try store.load())
        await diary.load()
        diary.draft = "Уже набранный синтетический черновик."
        await diary.processAudio()
        #expect(diary.draft == "Уже набранный синтетический черновик.")
        #expect(diary.error == "В записи не обнаружена речь.")
        #expect(try store.load() == nil)
        #expect(!diary.canRetryAudio)
        #expect(await service.commands.isEmpty)
    }

    @Test func correctionEnvelopeCannotBeReadAsAnOlderDiaryOrChangedToCreation() throws {
        let source = source()
        let target = JournalEditTarget(id: source.id, revision: source.revision, originalText: source.text)
        let command = try DesktopCommand.correctJournalMessage(target, text: "Corrected 😀")
        #expect(command.isDiaryCorrection && command.diaryCorrection?.revision == 3)
        let bytes = try JSONEncoder().encode(command)
        let restored = try JSONDecoder().decode(DesktopCommand.self, from: bytes)
        #expect(restored.id == command.id && restored.body == command.body)
        let request = try client().mutationRequest(restored)
        #expect(request.httpMethod == "PATCH")
        #expect(request.url?.path == "/api/v1/messages/\(source.id.uuidString)")
        var envelope = try #require(JSONSerialization.jsonObject(with: bytes) as? [String: Any])
        #expect(envelope["format"] as? Int == 3)
        envelope["format"] = 2
        let downgraded = try JSONSerialization.data(withJSONObject: envelope)
        #expect(throws: (any Error).self) { try JSONDecoder().decode(DesktopCommand.self, from: downgraded) }
        #expect(throws: (any Error).self) { try DesktopCommand.correctJournalMessage(target, text: source.text) }
    }

    @Test @MainActor func editingFetchesCurrentVersionAndNeverReplacesAnUnsavedDraft() async throws {
        let root = try root()
        defer { try? FileManager.default.removeItem(at: root) }
        let current = source()
        let stale = JournalMessage(
            id: current.id, conversationId: current.conversationId, revision: 1,
            role: "owner", text: "Old source", recordedAt: current.recordedAt, savedReply: nil)
        let service = JournalStub(correctionEnabled: true, source: current)
        let state = try AssessmentWorkspace(service: service, journal: FilePendingAssessmentJournal(runtimeRoot: root))
        let diary = JournalWorkspace(service: service, delivery: state.delivery)
        await diary.load()
        diary.draft = "Unsaved new entry"
        await diary.beginEditing(stale)
        #expect(diary.editing == nil && diary.draft == "Unsaved new entry")
        diary.draft = ""
        await diary.beginEditing(stale)
        #expect(diary.editing?.revision == 3 && diary.draft == current.text && !diary.canSend)
        diary.draft = "Changed source"
        await diary.send()
        #expect(diary.editing == nil && diary.draft.isEmpty)
        #expect(await service.commands.first?.isDiaryCorrection == true)
    }

    @Test @MainActor func correctionLostResponseRestoresTargetAndCrossTabReplayCannotCreateNewEntry() async throws {
        let root = try root()
        defer { try? FileManager.default.removeItem(at: root) }
        let current = source()
        let service = JournalStub(failFirst: true, correctionEnabled: true, source: current)
        var state: AssessmentWorkspace? = try AssessmentWorkspace(
            service: service, journal: FilePendingAssessmentJournal(runtimeRoot: root))
        var diary: JournalWorkspace? = JournalWorkspace(service: service, delivery: state!.delivery)
        await diary!.load()
        await diary!.beginEditing(current)
        diary!.draft = "Synthetic durable correction"
        await diary!.send()
        let command = try #require(state!.pending)
        diary = nil
        state = nil
        let restarted = try AssessmentWorkspace(
            service: service, journal: FilePendingAssessmentJournal(runtimeRoot: root))
        let restored = JournalWorkspace(service: service, delivery: restarted.delivery)
        #expect(restored.editing?.id == current.id && restored.editing?.revision == 3)
        #expect(restored.draft == "Synthetic durable correction")
        await restarted.retrySave()
        await restored.send()
        #expect(restored.draft.isEmpty && restored.editing == nil)
        let commands = await service.commands
        #expect(commands.count == 2 && commands.allSatisfy { $0.id == command.id && $0.body == command.body })
    }

    @Test @MainActor func rejectedCorrectionRetainsTextAndRevisionUntilExplicitCancel() async throws {
        let root = try root()
        defer { try? FileManager.default.removeItem(at: root) }
        let current = source()
        let service = JournalStub(rejection: 409, correctionEnabled: true, source: current)
        let state = try AssessmentWorkspace(service: service, journal: FilePendingAssessmentJournal(runtimeRoot: root))
        let diary = JournalWorkspace(service: service, delivery: state.delivery)
        await diary.load()
        await diary.beginEditing(current)
        diary.draft = "My retained correction"
        await diary.send()
        #expect(state.pending == nil && diary.editing?.revision == 3 && diary.draft == "My retained correction")
        #expect(!diary.canStartEditing && state.saveError?.contains("уже изменена") == true)
        diary.cancelEditing()
        #expect(diary.editing == nil && diary.draft.isEmpty && diary.canStartEditing)
    }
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
        #expect(throws: ClientFailure.self) { try DesktopCommand.journalText(String(repeating: "😀", count: 20001)) }
        #expect(throws: ClientFailure.self) { try DesktopCommand.journalText(" \n ") }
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
