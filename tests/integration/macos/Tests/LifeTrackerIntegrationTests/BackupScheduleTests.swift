import Foundation
import Testing

@testable import LifeTrackerClient
@testable import LifeTrackerDomain
@testable import LifeTrackerInfrastructure
@testable import LifeTrackerPresentation

struct BackupScheduleTests {
    private func date(_ text: String) throws -> Date {
        try #require(ISO8601DateFormatter().date(from: text))
    }

    @Test @MainActor func journalPauseBlocksWritesAndDetectsLeaseTheft() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: root) }
        let journal = try FilePendingAssessmentJournal(runtimeRoot: root)
        let command = try AssessmentCommand.record(
            observedAt: .now, values: [.init(metric: .energy, score: 8)], comment: "")
        try journal.store(command)
        try journal.suspendLease()
        #expect(throws: ClientFailure.self) { try journal.clear() }
        #expect(throws: ClientFailure.self) { try journal.store(command) }
        do {
            let competitor = try FilePendingAssessmentJournal(runtimeRoot: root)
            #expect(throws: ClientFailure.self) { try journal.resumeLease() }
            // Keep the competitor alive through the failed reacquisition.
            #expect(try competitor.load()?.id == command.id)
        }
        try journal.resumeLease()
        #expect(try journal.load()?.id == command.id)
    }

    @Test @MainActor func changedPendingBytesNeverResumeWriting() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: root) }
        let journal = try FilePendingAssessmentJournal(runtimeRoot: root)
        let first = try AssessmentCommand.record(
            observedAt: .now, values: [.init(metric: .energy, score: 8)], comment: "")
        try journal.store(first)
        try journal.suspendLease()
        do {
            let competitor = try FilePendingAssessmentJournal(runtimeRoot: root)
            try competitor.clear()
            #expect(try competitor.load() == nil)
        }
        #expect(throws: ClientFailure.self) { try journal.resumeLease() }
        #expect(throws: ClientFailure.self) { try journal.store(first) }
    }
}
