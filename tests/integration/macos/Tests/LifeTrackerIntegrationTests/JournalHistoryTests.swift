import Foundation
import Testing

@testable import LifeTrackerClient
@testable import LifeTrackerDomain
@testable import LifeTrackerInfrastructure
@testable import LifeTrackerPresentation

private actor HistoryService: JournalServicing, DeliveryServicing {
    var requests: [(UUID, Int?)] = []
    var failMore = false
    let malformed: Bool
    let heldId: UUID?
    private var held: CheckedContinuation<JournalTextHistoryPage, any Error>?
    private var started: CheckedContinuation<Void, Never>?

    init(heldId: UUID? = nil, malformed: Bool = false) {
        self.heldId = heldId
        self.malformed = malformed
    }
    func submit(_ command: DesktopCommand) async throws -> AssessmentReceipt {
        AssessmentReceipt(commandId: command.id, status: "completed")
    }
    func journalTextAvailable() async throws -> Bool { true }
    func journalHistoryAvailable() async throws -> Bool { true }
    func journalMessages(cursor: String?) async throws -> JournalMessagePage {
        JournalMessagePage(items: [], nextCursor: nil)
    }
    func page(_ id: UUID, before: Int?) -> JournalTextHistoryPage {
        let values = before == nil ? [3, 2] : [1]
        return JournalTextHistoryPage(
            messageId: id,
            items: values.map { JournalTextVersion(revision: $0, text: "Synthetic \(id) v\($0)", savedAt: .now) },
            nextBeforeRevision: malformed ? 4 : (before == nil ? 2 : nil))
    }
    func journalHistory(id: UUID, beforeRevision: Int?) async throws -> JournalTextHistoryPage {
        requests.append((id, beforeRevision))
        if beforeRevision != nil && failMore { throw URLError(.networkConnectionLost) }
        if id == heldId && beforeRevision == nil {
            return try await withCheckedThrowingContinuation {
                held = $0
                started?.resume()
                started = nil
            }
        }
        return page(id, before: beforeRevision)
    }
    func waitUntilStarted() async {
        if held != nil { return }
        await withCheckedContinuation { started = $0 }
    }
    func release() {
        if let heldId { held?.resume(returning: page(heldId, before: nil)) }
        held = nil
    }
    func setFailMore(_ value: Bool) { failMore = value }
}

struct JournalHistoryTests {
    private func root() throws -> URL {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        return root
    }

    @Test @MainActor func historyPaginationRetriesWithoutLosingVersionsAndHonorsBackupPause() async throws {
        let root = try root()
        defer { try? FileManager.default.removeItem(at: root) }
        let service = HistoryService()
        let delivery = try PendingDelivery(service: service, journal: FilePendingAssessmentJournal(runtimeRoot: root))
        let history = JournalHistoryWorkspace(service: service, delivery: delivery)
        let id = UUID()
        await history.open(id)
        #expect(history.versions.map(\.revision) == [3, 2])
        await service.setFailMore(true)
        await history.loadMore()
        #expect(history.error != nil && history.nextBeforeRevision == 2 && history.versions.count == 2)
        await service.setFailMore(false)
        await history.loadMore()
        #expect(history.error == nil && history.versions.map(\.revision) == [3, 2, 1])
        let count = await service.requests.count
        await history.loadMore()
        #expect(await service.requests.count == count)
        try delivery.beginBackupPause()
        await history.open(id)
        #expect(await service.requests.count == count)
        try delivery.endBackupPause()
    }

    @Test @MainActor func lateResultsCannotReplaceAnotherMessageOrReopenClosedHistory() async throws {
        let root = try root()
        defer { try? FileManager.default.removeItem(at: root) }
        let first = UUID()
        let second = UUID()
        let service = HistoryService(heldId: first)
        let delivery = try PendingDelivery(service: service, journal: FilePendingAssessmentJournal(runtimeRoot: root))
        let journal = JournalWorkspace(service: service, delivery: delivery)
        let request = Task { await journal.history.open(first) }
        await service.waitUntilStarted()
        #expect(journal.busy)
        await journal.history.open(second)
        await service.release()
        await request.value
        #expect(journal.history.messageId == second && !journal.busy)
        #expect(journal.history.versions.allSatisfy { $0.text.contains(second.uuidString) })
        let closing = Task { await journal.history.open(first) }
        await service.waitUntilStarted()
        journal.history.close()
        #expect(journal.busy && journal.history.versions.isEmpty)
        await service.release()
        await closing.value
        #expect(!journal.busy && journal.history.messageId == nil && journal.history.versions.isEmpty)
    }

    @Test @MainActor func invalidContinuationNeverEntersVisibleHistory() async throws {
        let root = try root()
        defer { try? FileManager.default.removeItem(at: root) }
        let service = HistoryService(malformed: true)
        let delivery = try PendingDelivery(service: service, journal: FilePendingAssessmentJournal(runtimeRoot: root))
        let history = JournalHistoryWorkspace(service: service, delivery: delivery)
        await history.open(UUID())
        #expect(history.versions.isEmpty && history.error != nil && history.nextBeforeRevision == nil)
    }

    @Test func historyRequestUsesExplicitExclusiveBoundary() throws {
        let client = try LocalAPIClient(
            baseURL: #require(URL(string: "http://127.0.0.1:17841/api/v1")), ownerToken: "synthetic")
        let id = UUID()
        let request = try client.journalHistoryRequest(id: id, beforeRevision: 4)
        #expect(request.url?.path == "/api/v1/messages/\(id.uuidString)/history")
        let url = try #require(request.url)
        let components = try #require(URLComponents(url: url, resolvingAgainstBaseURL: false))
        #expect(components.queryItems?.last?.value == "4")
        #expect(throws: ClientFailure.self) { try client.journalHistoryRequest(id: id, beforeRevision: 0) }
    }
}
