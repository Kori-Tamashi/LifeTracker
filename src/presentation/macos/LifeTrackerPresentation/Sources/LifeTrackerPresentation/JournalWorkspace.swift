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
    public var historyTarget: JournalMessage?
    public let history: JournalHistoryWorkspace
    public var busy: Bool { loading || history.loading }
    public private(set) var editing: JournalEditTarget?
    public private(set) var error: String?
    public let delivery: PendingDelivery
    private let service: any JournalServicing
    private var submittedText: String?
    private var draftCommandId: UUID?
    private var reloadRequested = false

    public init(service: any JournalServicing, delivery: PendingDelivery) {
        self.service = service
        self.delivery = delivery
        history = JournalHistoryWorkspace(service: service, delivery: delivery)
        draft = delivery.pending?.diaryText ?? ""
        draftCommandId = delivery.pending?.isDiary == true ? delivery.pending?.id : nil
        submittedText = delivery.pending?.diaryText
        editing = delivery.pending?.diaryCorrection
    }
    public var canSend: Bool {
        available == true && !loading && !delivery.saving && delivery.pending == nil && !delivery.backupPaused
            && !draft.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty && draft.unicodeScalars.count <= 20000
            && (editing == nil || (correctionAvailable && draft != editing?.originalText))
    }
    public var canStartEditing: Bool {
        available == true && correctionAvailable && !loading && editing == nil && draft.isEmpty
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
            }
            guard available == true else { return }
            let page = try await service.journalMessages(cursor: reset ? nil : nextCursor)
            if reset { records = page.items } else { records.append(contentsOf: page.items) }
            nextCursor = page.nextCursor
        } catch {
            self.error = "Не удалось загрузить дневник. Обновите список с начала или повторите загрузку."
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
