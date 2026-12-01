import Foundation
import LifeTrackerClient
import LifeTrackerDomain
import Observation

@MainActor @Observable
public final class JournalHistoryWorkspace {
    public private(set) var messageId: UUID?
    public private(set) var versions: [JournalTextVersion] = []
    public private(set) var nextBeforeRevision: Int?
    public private(set) var error: String?
    public var loading: Bool { inFlight > 0 }
    private var inFlight = 0
    private var generation = 0
    private let service: any JournalServicing
    private let delivery: PendingDelivery

    public init(service: any JournalServicing, delivery: PendingDelivery) {
        self.service = service
        self.delivery = delivery
    }
    public func open(_ id: UUID) async {
        generation += 1
        messageId = id
        versions = []
        nextBeforeRevision = nil
        error = nil
        await read(id, before: nil, fence: generation)
    }
    public func loadMore() async {
        guard !loading, let messageId, let nextBeforeRevision else { return }
        await read(messageId, before: nextBeforeRevision, fence: generation)
    }
    public func close() {
        generation += 1
        messageId = nil
        versions = []
        nextBeforeRevision = nil
        error = nil
    }
    private func read(_ id: UUID, before: Int?, fence: Int) async {
        guard !delivery.backupPaused else { return }
        inFlight += 1
        defer { inFlight -= 1 }
        do {
            let page = try await service.journalHistory(id: id, beforeRevision: before)
            guard generation == fence, !Task.isCancelled else { return }
            guard page.messageId == id, page.items.count <= 25,
                page.items.allSatisfy({ $0.revision > 0 && (before == nil || $0.revision < before!) }),
                zip(page.items, page.items.dropFirst()).allSatisfy({ $0.0.revision > $0.1.revision }),
                page.nextBeforeRevision == nil
                    || (page.nextBeforeRevision == page.items.last?.revision && page.nextBeforeRevision! > 1)
            else { throw ClientFailure.invalidResponse }
            if before == nil { versions = page.items } else { versions.append(contentsOf: page.items) }
            nextBeforeRevision = page.nextBeforeRevision
            error = nil
        } catch {
            if generation == fence && !Task.isCancelled {
                self.error = "Не удалось загрузить историю. Повторите загрузку."
            }
        }
    }
}
