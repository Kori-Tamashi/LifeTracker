import AVFoundation
import Foundation
import LifeTrackerClient
import LifeTrackerDomain
import Observation

@MainActor @Observable
public final class JournalWorkspace {
    public var draft: String
    public private(set) var records: [JournalMessage] = []
    public private(set) var nextCursor: String?
    public private(set) var loading = false
    public private(set) var available: Bool?
    public private(set) var correctionAvailable = false
    public private(set) var historyAvailable = false
    public private(set) var behaviorAvailable = false
    public let behavior: BehaviorWorkspace?
    public private(set) var experimentalReplyAvailable = false
    public private(set) var experimentalAudioAvailable = false
    public private(set) var audioWorking = false
    private var recorder: JournalAudioRecorder?
    private var pendingAudio: (command: UUID, data: Data)?
    private var transcriptionId: UUID?
    private let transcriptionStore: (any PendingJournalTranscriptionStore)?
    public var recording: Bool { recorder != nil }
    public var canRetryAudio: Bool { pendingAudio != nil || transcriptionId != nil }
    public private(set) var replyingTo: UUID?
    private var replies: [UUID: (revision: Int, message: JournalMessage)] = [:]
    public var historyTarget: JournalMessage?
    public let history: JournalHistoryWorkspace
    public var busy: Bool {
        loading || history.loading || behavior?.loading == true || replyingTo != nil || audioWorking || recording
    }
    public private(set) var editing: JournalEditTarget?
    public private(set) var error: String?
    public let delivery: PendingDelivery
    private let service: any JournalServicing
    private var submittedText: String?
    private var draftCommandId: UUID?
    private var reloadRequested = false

    public convenience init(service: any JournalServicing, delivery: PendingDelivery) {
        self.init(service: service, delivery: delivery, transcriptionStore: nil, pendingTranscription: nil)
    }

    public init(
        service: any JournalServicing, delivery: PendingDelivery,
        transcriptionStore: (any PendingJournalTranscriptionStore)?, pendingTranscription: UUID?,
        behaviorService: (any BehaviorPatternServicing)? = nil
    ) {
        self.transcriptionStore = transcriptionStore
        transcriptionId = pendingTranscription
        self.service = service
        self.delivery = delivery
        behavior = behaviorService.map { BehaviorWorkspace(service: $0, delivery: delivery) }
        history = JournalHistoryWorkspace(service: service, delivery: delivery)
        draft = delivery.pending?.diaryText ?? ""
        draftCommandId = delivery.pending?.isDiary == true ? delivery.pending?.id : nil
        submittedText = delivery.pending?.diaryText
        editing = delivery.pending?.diaryCorrection
    }
    public var canSend: Bool {
        available == true && !loading && !audioWorking && !recording && !delivery.saving && delivery.pending == nil
            && !delivery.backupPaused
            && !draft.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty && draft.unicodeScalars.count <= 20000
            && (editing == nil || (correctionAvailable && draft != editing?.originalText))
    }
    public var canStartEditing: Bool {
        available == true && correctionAvailable && !loading && editing == nil && draft.isEmpty
            && !recording && !audioWorking && !canRetryAudio
            && delivery.pending == nil && !delivery.saving && !delivery.backupPaused
    }
    public func beginEditing(_ record: JournalMessage) async {
        guard canStartEditing else { return }
        loading = true
        defer { finishLoading() }
        do {
            let current = try await service.journalMessage(id: record.id)
            guard draft.isEmpty, editing == nil, delivery.pending == nil, !delivery.backupPaused,
                current.id == record.id, current.role == "owner", current.revision > 0
            else { return }
            editing = JournalEditTarget(id: current.id, revision: current.revision, originalText: current.text)
            draft = current.text
            error = nil
        } catch { self.error = "Не удалось открыть актуальную запись для исправления." }
    }
    public func cancelEditing() {
        guard editing != nil, delivery.pending == nil, !delivery.saving, !delivery.backupPaused, !loading else {
            return
        }
        editing = nil
        draft = ""
    }

    private func clearAcknowledgedDraft() {
        if let draftCommandId, delivery.lastCompletedId == draftCommandId {
            if draft == submittedText { draft = "" }
            self.draftCommandId = nil
            submittedText = nil
            editing = nil
        }
    }

    private func finishLoading() {
        loading = false
        if reloadRequested {
            reloadRequested = false
            Task { await load() }
        }
    }

    public func load(reset: Bool = true) async {
        clearAcknowledgedDraft()
        if loading {
            if reset { reloadRequested = true }
            return
        }
        guard !delivery.backupPaused, reset || nextCursor != nil else { return }
        loading = true
        self.error = nil
        defer { finishLoading() }
        do {
            if reset {
                let support = try await service.journalSupport()
                available = support.text
                correctionAvailable = support.correction
                historyAvailable = support.history
                behaviorAvailable = support.behavior
                experimentalReplyAvailable = support.experimentalReply
                experimentalAudioAvailable = support.experimentalAudio
            }
            guard available == true else { return }
            let page = try await service.journalMessages(cursor: reset ? nil : nextCursor)
            // A refreshed server page is authoritative: memory corrections may invalidate a reply
            // without changing the owner note's revision.
            for item in page.items { replies.removeValue(forKey: item.id) }
            if reset { records = page.items } else { records.append(contentsOf: page.items) }
            nextCursor = page.nextCursor
        } catch {
            self.error = "Не удалось загрузить дневник. Обновите список с начала или повторите загрузку."
        }
    }
    public func startRecording() async {
        guard experimentalAudioAvailable, !audioWorking, !recording, !canRetryAudio,
            editing == nil, !delivery.backupPaused, delivery.pending == nil
        else { return }
        audioWorking = true
        error = nil
        defer { audioWorking = false }
        guard await AVCaptureDevice.requestAccess(for: .audio) else {
            error = "Для записи нужен доступ к микрофону."
            return
        }
        do { recorder = try JournalAudioRecorder() } catch { self.error = "Не удалось начать запись." }
    }

    public func discardRecording() {
        recorder?.discard()
        recorder = nil
    }

    public func finishRecording() async {
        guard let recorder, !audioWorking else { return }
        self.recorder = nil
        do { pendingAudio = (UUID(), try recorder.finish()) } catch {
            self.error = "Не удалось сохранить запись."
            return
        }
        await processAudio()
    }

    public func processAudio() async {
        guard !audioWorking, !delivery.backupPaused, editing == nil, delivery.pending == nil else { return }
        audioWorking = true
        error = nil
        defer { audioWorking = false }
        do {
            if let audio = pendingAudio {
                do {
                    let id = try await service.submitJournalAudio(audio.data, commandID: audio.command)
                    try transcriptionStore?.store(id)
                    transcriptionId = id
                    pendingAudio = nil
                } catch ClientFailure.rejected {
                    pendingAudio = nil
                    error = "Не удалось принять аудио. Запишите заметку заново."
                    return
                }
            }
            guard let transcriptionId else { return }
            for _ in 0..<120 {
                let job = try await service.journalTranscription(id: transcriptionId)
                if job.state == "completed" {
                    try transcriptionStore?.store(nil)
                    self.transcriptionId = nil
                    if let transcript = job.transcript {
                        draft = draft.isEmpty ? transcript : draft + "\n" + transcript
                    } else {
                        error = "В записи не обнаружена речь."
                    }
                    return
                }
                if job.state == "failed" || job.state == "cancelled" {
                    try transcriptionStore?.store(nil)
                    self.transcriptionId = nil
                    error = "Не удалось расшифровать запись."
                    return
                }
                try await Task.sleep(for: .milliseconds(500))
            }
            error = "Расшифровка ещё выполняется. Можно проверить её повторно."
        } catch {
            self.error = "Не удалось получить расшифровку. Можно повторить."
        }
    }

    public func replyText(for record: JournalMessage) -> String? {
        if let reply = replies[record.id], reply.revision == record.revision { return reply.message.text }
        return record.savedReply?.text
    }

    public func requestReply(to record: JournalMessage) async {
        guard experimentalReplyAvailable, replyingTo == nil, !delivery.backupPaused else { return }
        replyingTo = record.id
        error = nil
        defer { replyingTo = nil }
        do {
            let reply = try await service.generateJournalReply(id: record.id, revision: record.revision)
            guard reply.role == "assistant", reply.conversationId == record.conversationId else {
                throw ClientFailure.invalidResponse
            }
            replies[record.id] = (record.revision, reply)
        } catch ClientFailure.rejected(.revisionConflict) {
            await load()
            self.error = "Запись или её контекст изменились. Запросите ответ повторно."
        } catch {
            self.error = "Не удалось получить локальный ответ. Проверьте модель или обновите запись."
        }
    }

    public func send() async {
        clearAcknowledgedDraft()
        guard canSend else { return }
        do {
            let command =
                try editing.map { try DesktopCommand.correctJournalMessage($0, text: draft) }
                ?? DesktopCommand.journalText(draft)
            draftCommandId = command.id
            submittedText = draft
            if await delivery.save(command) { await reconcileDelivery() }
        } catch { self.error = "Введите текст длиной до 20 000 символов." }
    }
    public func retry() async {
        guard available == true, delivery.pending?.isDiary == true else { return }
        guard delivery.pending?.isDiaryCorrection != true || correctionAvailable else { return }
        if await delivery.retrySave() { await reconcileDelivery() }
    }
    public func reconcileDelivery() async {
        clearAcknowledgedDraft()
        await load()
    }
}
