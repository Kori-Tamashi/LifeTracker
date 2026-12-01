import Foundation
import Testing

@testable import LifeTrackerClient
@testable import LifeTrackerDomain
@testable import LifeTrackerPresentation

struct BackupScheduleTests {
    private func date(_ text: String) throws -> Date {
        try #require(ISO8601DateFormatter().date(from: text))
    }

    @Test @MainActor func moscowBoundaryDedupRetryAndMissedDays() throws {
        let schedule = DailyBackupSchedule()
        let morning = try date("2026-11-21T06:00:00Z")
        #expect(!schedule.isDue(at: morning.addingTimeInterval(-1)))
        #expect(schedule.isDue(at: morning))
        schedule.failed(at: morning)
        #expect(!schedule.isDue(at: morning.addingTimeInterval(899)))
        #expect(schedule.isDue(at: morning.addingTimeInterval(900)))
        schedule.succeeded(at: morning.addingTimeInterval(900))
        #expect(!schedule.isDue(at: morning.addingTimeInterval(3600)))
        #expect(schedule.isDue(at: morning.addingTimeInterval(4 * 86400)))
        schedule.succeeded(at: morning.addingTimeInterval(4 * 86400))
        #expect(!schedule.isDue(at: morning.addingTimeInterval(4 * 86400 + 60)))
    }

    @Test @MainActor func beforeNineSuccessCannotSuppressTheMorningAttempt() throws {
        let schedule = DailyBackupSchedule()
        let morning = try date("2026-11-21T06:00:00Z")
        schedule.succeeded(at: morning.addingTimeInterval(-1))
        #expect(schedule.isDue(at: morning))
    }

}
