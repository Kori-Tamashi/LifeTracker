import Foundation
import LifeTrackerClient
import LifeTrackerDomain
import Observation

@MainActor @Observable
public final class AssessmentWorkspace {
    public private(set) var records: [AssessmentRecord] = []
    public private(set) var nextCursor: String?
    public private(set) var historyLoading = false
    public private(set) var historyError: String?
    public let delivery: PendingDelivery
    public var saving: Bool { delivery.saving }
    public var backupPaused: Bool { delivery.backupPaused }
    public var saveError: String? { delivery.error }
    public var pending: DesktopCommand? { delivery.pending }
    public var savedCount: Int { delivery.savedCount }
    private var reloadRequested = false
    private let service: any AssessmentServicing

    public init(service: any AssessmentServicing, journal: any PendingAssessmentJournal) throws {
        self.service = service
        delivery = try PendingDelivery(service: service, journal: journal)
    }

    public func loadHistory(reset: Bool = true) async {
        if historyLoading {
            if reset { reloadRequested = true }
            return
        }
        guard reset || nextCursor != nil else { return }
        historyLoading = true
        historyError = nil
        defer {
            historyLoading = false
            if reloadRequested {
                reloadRequested = false
                Task { await loadHistory() }
            }
        }
        do {
            let page = try await service.history(cursor: reset ? nil : nextCursor)
            if reset { records = page.items } else { records.append(contentsOf: page.items) }
            nextCursor = page.nextCursor
        } catch {
            historyError = "Не удалось загрузить историю. Повторите загрузку или обновите список с начала."
        }
    }

    public func save(_ command: AssessmentCommand) async {
        if await delivery.save(command) { await loadHistory() }
    }

    public func retrySave() async {
        if await delivery.retrySave() { await loadHistory() }
    }
    public func beginBackupPause() throws { try delivery.beginBackupPause() }
    public func endBackupPause() throws { try delivery.endBackupPause() }
}
