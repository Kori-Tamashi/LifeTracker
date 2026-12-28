import Foundation
import Testing

@testable import LifeTrackerClient
@testable import LifeTrackerPresentation

/// Passive port fixture: no transport, filesystem, timers, or implementation of server rules.
@MainActor final class MemoryPendingJournal: BackupPausableJournal {
    var command: DesktopCommand?
    var storeFails = false
    var clearFails = false
    var resumeFails = false
    var suspendFails = false
    var suspended = false
    func load() throws -> DesktopCommand? { command }
    func store(_ command: DesktopCommand) throws {
        if storeFails { throw ClientFailure.unavailable }
        self.command = command
    }
    func clear() throws {
        if clearFails { throw ClientFailure.unavailable }
        command = nil
    }
    func suspendLease() throws {
        if suspendFails { throw ClientFailure.unavailable }
        suspended = true
    }
    func resumeLease() throws {
        if resumeFails { throw ClientFailure.unavailable }
        suspended = false
    }
}

actor DeliveryServiceFixture: DeliveryServicing {
    enum Outcome: Sendable { case completed, unavailable, conflict, rejected, wrongIdentity, wrongStatus, cancelled }
    var outcomes: [Outcome]
    var commands: [DesktopCommand] = []
    init(_ outcomes: [Outcome] = [.completed]) { self.outcomes = outcomes }
    func submit(_ command: DesktopCommand) async throws -> AssessmentReceipt {
        commands.append(command)
        switch outcomes.removeFirst() {
        case .completed: return AssessmentReceipt(commandId: command.id, status: "completed")
        case .unavailable: throw ClientFailure.unavailable
        case .cancelled: throw CancellationError()
        case .conflict: throw ClientFailure.rejected(.revisionConflict)
        case .rejected: throw ClientFailure.rejected(.invalidInput)
        case .wrongIdentity: return AssessmentReceipt(commandId: UUID(), status: "completed")
        case .wrongStatus: return AssessmentReceipt(commandId: command.id, status: "queued")
        }
    }
}

enum CommandMother {
    static func assessment() throws -> DesktopCommand {
        try .record(
            observedAt: Date(timeIntervalSince1970: 1_800_000_000),
            values: [.init(metric: .energy, score: 8)], comment: "Synthetic")
    }
}

struct DeliveryCoordinatorTests {
    @Test @MainActor func completedCommandClearsPendingOnlyAfterMatchingReceipt() async throws {
        let journal = MemoryPendingJournal()
        let service = DeliveryServiceFixture()
        let coordinator = try DeliveryCoordinator(service: service, journal: journal)
        let command = try CommandMother.assessment()
        #expect(await coordinator.save(command))
        #expect(coordinator.pending == nil && journal.command == nil)
        #expect(coordinator.savedCount == 1 && coordinator.lastCompletedId == command.id)
        #expect(!coordinator.saving && coordinator.problem == nil)
        #expect(!(await coordinator.retrySave()))
        #expect(await service.commands.count == 1)
    }

    @Test(arguments: [DeliveryServiceFixture.Outcome.unavailable, .wrongIdentity, .wrongStatus, .cancelled])
    @MainActor func uncertainOutcomeRetainsIdentityAndRetriesSamePayload(_ failure: DeliveryServiceFixture.Outcome)
        async throws
    {
        let journal = MemoryPendingJournal()
        let service = DeliveryServiceFixture([failure, .completed])
        let first = try DeliveryCoordinator(service: service, journal: journal)
        let command = try CommandMother.assessment()
        #expect(!(await first.save(command)))
        #expect(first.problem == .responseUnavailable && journal.command?.id == command.id)
        #expect(!(await first.save(try CommandMother.assessment())))
        let restarted = try DeliveryCoordinator(service: service, journal: journal)
        #expect(await restarted.retrySave())
        let sent = await service.commands
        #expect(sent.count == 2 && sent[0].id == sent[1].id && sent[0].body == sent[1].body)
    }

    @Test(arguments: [DeliveryServiceFixture.Outcome.conflict, .rejected])
    @MainActor func finalInputRejectionReleasesPendingWithoutCountingSuccess(_ failure: DeliveryServiceFixture.Outcome)
        async throws
    {
        let journal = MemoryPendingJournal()
        let service = DeliveryServiceFixture([failure])
        let coordinator = try DeliveryCoordinator(service: service, journal: journal)
        #expect(!(await coordinator.save(try CommandMother.assessment())))
        #expect(coordinator.pending == nil && journal.command == nil && coordinator.savedCount == 0)
        #expect(coordinator.problem == (failure == .conflict ? .revisionConflict : .rejected))
    }

    @Test @MainActor func persistenceFailureNeverCallsServiceAndClearFailureRetainsPending() async throws {
        let journal = MemoryPendingJournal()
        let service = DeliveryServiceFixture([.conflict, .completed])
        let coordinator = try DeliveryCoordinator(service: service, journal: journal)
        journal.storeFails = true
        #expect(!(await coordinator.save(try CommandMother.assessment())))
        #expect(coordinator.problem == .persistence && coordinator.pending == nil)
        #expect(await service.commands.isEmpty)
        journal.storeFails = false
        journal.clearFails = true
        #expect(!(await coordinator.save(try CommandMother.assessment())))
        #expect(coordinator.problem == .clearFailed && coordinator.pending != nil)
        journal.clearFails = false
        #expect(await coordinator.retrySave())
    }

    @Test @MainActor func failureToClearSuccessfulReceiptRetainsCommandForSafeReplay() async throws {
        let journal = MemoryPendingJournal()
        journal.clearFails = true
        let service = DeliveryServiceFixture([.completed, .completed])
        let coordinator = try DeliveryCoordinator(service: service, journal: journal)
        #expect(!(await coordinator.save(try CommandMother.assessment())))
        #expect(coordinator.pending != nil && coordinator.savedCount == 0)
        journal.clearFails = false
        #expect(await coordinator.retrySave())
    }

    @Test @MainActor func pauseBlocksSubmissionAndFailedResumeStaysPaused() async throws {
        let journal = MemoryPendingJournal()
        let service = DeliveryServiceFixture()
        let coordinator = try DeliveryCoordinator(service: service, journal: journal)
        #expect(throws: ClientFailure.self) { try coordinator.endBackupPause() }
        journal.suspendFails = true
        #expect(throws: ClientFailure.self) { try coordinator.beginBackupPause() }
        #expect(!coordinator.backupPaused)
        journal.suspendFails = false
        try coordinator.beginBackupPause()
        #expect(journal.suspended)
        #expect(throws: ClientFailure.self) { try coordinator.beginBackupPause() }
        #expect(!(await coordinator.save(try CommandMother.assessment())))
        #expect(!(await coordinator.retrySave()))
        journal.resumeFails = true
        #expect(throws: ClientFailure.self) { try coordinator.endBackupPause() }
        #expect(coordinator.backupPaused && coordinator.problem == .leaseUnavailable)
        journal.resumeFails = false
        try coordinator.endBackupPause()
        #expect(!coordinator.backupPaused && !journal.suspended)
        #expect(await coordinator.save(try CommandMother.assessment()))
    }

    @Test @MainActor func projectionReflectsCoordinatorStateAndRecoveryMessages() async throws {
        let journal = MemoryPendingJournal()
        let delivery = try PendingDelivery(
            service: DeliveryServiceFixture([.unavailable, .completed]), journal: journal)
        #expect(!(await delivery.save(try .journalText("Synthetic note"))))
        #expect(delivery.pending?.isDiary == true && delivery.error != nil)
        try delivery.beginBackupPause()
        #expect(delivery.backupPaused)
        try delivery.endBackupPause()
        #expect(await delivery.retrySave())
        #expect(delivery.pending == nil && delivery.savedCount == 1 && delivery.error == nil)
    }
}

extension DeliveryCoordinatorTests {
    @Test(arguments: [true, false]) @MainActor
    func manualMaintenanceReleasesLeaseBeforeStoppingAndResumesOnlyOnFailure(_ stopped: Bool) async throws {
        let journal = MemoryPendingJournal()
        let service = DeliveryServiceFixture()
        let coordinator = try DeliveryCoordinator(service: service, journal: journal)
        let result = try await coordinator.stopForMaintenance {
            #expect(journal.suspended && coordinator.backupPaused)
            return stopped
        }
        #expect(result == stopped && journal.suspended == stopped && coordinator.backupPaused == stopped)
        if stopped { #expect(!(await coordinator.save(try CommandMother.assessment()))) }
        #expect(await service.commands.isEmpty)
    }

    @Test @MainActor func failedLeaseReleaseNeverStopsCoreAndFailedResumeKeepsWritesBlocked() async throws {
        let journal = MemoryPendingJournal()
        let coordinator = try DeliveryCoordinator(service: DeliveryServiceFixture(), journal: journal)
        journal.suspendFails = true
        var called = false
        do {
            _ = try await coordinator.stopForMaintenance {
                called = true
                return true
            }
            Issue.record("A failed lease release must reject maintenance")
        } catch {}
        #expect(!called && !coordinator.backupPaused)
        journal.suspendFails = false
        journal.resumeFails = true
        do {
            _ = try await coordinator.stopForMaintenance { false }
            Issue.record("A failed lease recovery must remain blocked")
        } catch {}
        #expect(coordinator.backupPaused && coordinator.problem == .leaseUnavailable)
    }
}
