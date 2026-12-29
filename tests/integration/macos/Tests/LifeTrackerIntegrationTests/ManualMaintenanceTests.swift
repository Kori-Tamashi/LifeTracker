import Foundation
import Testing

@testable import LifeTrackerClient
@testable import LifeTrackerInfrastructure
@testable import LifeTrackerPresentation

private actor UnusedMaintenanceTransport: DeliveryServicing {
    func submit(_ command: DesktopCommand) async throws -> AssessmentReceipt { throw ClientFailure.unavailable }
}

struct ManualMaintenanceTests {
    @Test @MainActor func retainedScreenCannotKeepTheProfileLockedAfterManualStop() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: root) }
        let journal = try FilePendingAssessmentJournal(runtimeRoot: root)
        let command = try DesktopCommand.journalText("Синтетическая сохранённая отправка")
        try journal.store(command)
        let retainedScreen = try PendingDelivery(service: UnusedMaintenanceTransport(), journal: journal)
        #expect(throws: (any Error).self) { try FilePendingAssessmentJournal(runtimeRoot: root) }
        #expect(try await retainedScreen.stopForMaintenance { true })
        let replacement = try FilePendingAssessmentJournal(runtimeRoot: root)
        #expect(try replacement.load()?.id == command.id)
        #expect(retainedScreen.backupPaused && retainedScreen.pending?.id == command.id)
        #expect(!(await retainedScreen.save(command)))
        try replacement.suspendLease()
    }
}
