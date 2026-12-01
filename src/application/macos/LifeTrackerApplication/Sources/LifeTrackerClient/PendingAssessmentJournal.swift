import Foundation
import LifeTrackerDomain

@MainActor
public protocol PendingAssessmentJournal: AnyObject {
    func load() throws -> AssessmentCommand?
    func store(_ command: AssessmentCommand) throws
    func clear() throws
}

@MainActor
public protocol BackupPausableJournal: PendingAssessmentJournal {
    func suspendLease() throws
    func resumeLease() throws
}
