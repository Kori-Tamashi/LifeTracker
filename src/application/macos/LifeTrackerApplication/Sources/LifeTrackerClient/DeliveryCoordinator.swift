import Foundation

/// One durable desktop outbox shared by assessment and diary mutations.
@MainActor
public final class DeliveryCoordinator {
    public private(set) var pending: DesktopCommand?
    public private(set) var saving = false
    public private(set) var backupPaused = false
    public private(set) var problem: DeliveryProblem?
    public private(set) var savedCount = 0
    public private(set) var lastCompletedId: UUID?
    public var stateChanged: (@MainActor () -> Void)?
    private let service: any DeliveryServicing
    private let journal: any PendingAssessmentJournal

    public init(service: any DeliveryServicing, journal: any PendingAssessmentJournal) throws {
        self.service = service
        self.journal = journal
        pending = try journal.load()
        try pending?.validateDelivery()
    }

    @discardableResult public func save(_ command: DesktopCommand) async -> Bool {
        guard pending == nil, !saving, !backupPaused else { return false }
        do {
            try command.validateDelivery()
            try journal.store(command)
            pending = command
            return await retrySave()
        } catch {
            self.problem = .persistence
            stateChanged?()
            return false
        }
    }

    @discardableResult public func retrySave() async -> Bool {
        guard let command = pending, !saving, !backupPaused else { return false }
        saving = true
        self.problem = nil
        stateChanged?()
        defer {
            saving = false
            stateChanged?()
        }
        do {
            let receipt = try await service.submit(command)
            guard receipt.commandId == command.id, receipt.status == "completed" else {
                throw ClientFailure.invalidResponse
            }
            try journal.clear()
            pending = nil
            savedCount += 1
            lastCompletedId = command.id
            return true
        } catch ClientFailure.rejected(let rejection) {
            do { try journal.clear() } catch {
                self.problem = .clearFailed
                return false
            }
            pending = nil
            self.problem = rejection == .revisionConflict ? .revisionConflict : .rejected
        } catch {
            self.problem = .responseUnavailable
        }
        return false
    }

    /// Release explicitly: a closed SwiftUI screen may still retain this coordinator.
    public func stopForMaintenance(_ stop: () async -> Bool) async throws -> Bool {
        try beginBackupPause()
        guard await stop() else {
            try endBackupPause()
            return false
        }
        return true
    }

    public func beginBackupPause() throws {
        guard !saving, !backupPaused, let lease = journal as? any BackupPausableJournal else {
            throw ClientFailure.invalidResponse
        }
        try lease.suspendLease()
        backupPaused = true
        stateChanged?()
    }
    public func endBackupPause() throws {
        guard backupPaused, let lease = journal as? any BackupPausableJournal else {
            throw ClientFailure.invalidResponse
        }
        do {
            try lease.resumeLease()
            backupPaused = false
            stateChanged?()
        } catch {
            self.problem = .leaseUnavailable
            stateChanged?()
            throw error
        }
    }
}

public enum DeliveryProblem: Sendable {
    case persistence, clearFailed, revisionConflict, rejected, responseUnavailable, leaseUnavailable
}
