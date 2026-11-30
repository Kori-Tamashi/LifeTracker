import Foundation
import Observation

@MainActor @Observable
public final class JournalWorkspace {
    public var draft: String
    public private(set) var records: [JournalMessage] = []
    public private(set) var nextCursor: String?
    public private(set) var loading = false
    public private(set) var available: Bool?
    public private(set) var error: String?
    public let delivery: PendingDelivery
    private let service: any JournalServicing
    private var submittedText: String?
    private var draftCommandId: UUID?
    private var reloadRequested = false

    public init(service: any JournalServicing, delivery: PendingDelivery) {
        self.service = service
        self.delivery = delivery
        draft = delivery.pending?.diaryText ?? ""
        draftCommandId = delivery.pending?.isDiary == true ? delivery.pending?.id : nil
        submittedText = delivery.pending?.diaryText
    }
    public var canSend: Bool {
        available == true && !delivery.saving && delivery.pending == nil && !delivery.backupPaused
            && !draft.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty && draft.unicodeScalars.count <= 20000
    }

    private func clearAcknowledgedDraft() {
        if let draftCommandId, delivery.lastCompletedId == draftCommandId {
            if draft == submittedText { draft = "" }
            self.draftCommandId = nil
            submittedText = nil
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
        defer {
            loading = false
            if reloadRequested {
                reloadRequested = false
                Task { await load() }
            }
        }
        do {
            if reset { available = try await service.journalTextAvailable() }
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
            let command = try DesktopCommand.journalText(draft)
            draftCommandId = command.id
            submittedText = draft
            if await delivery.save(command) { await reconcileDelivery() }
        } catch { self.error = "Введите текст длиной до 20 000 символов." }
    }
    public func retry() async {
        guard available == true, delivery.pending?.isDiary == true else { return }
        if await delivery.retrySave() { await reconcileDelivery() }
    }
    public func reconcileDelivery() async {
        clearAcknowledgedDraft()
        await load()
    }
}
