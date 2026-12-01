import Foundation
import LifeTrackerClient
import LifeTrackerDomain

/// UI-facing lifecycle port, implemented only by the composition root.
@MainActor
public protocol BackupSession: AnyObject {
    var canMaintain: Bool { get }
    var maintenanceBusy: Bool { get }
    var automaticBackupRoot: URL? { get }
    var ownsHost: Bool { get }
    var saving: Bool { get }
    var stopping: Bool { get }
    func configureAutomaticBackup(_ root: URL?)
    func stopForMaintenance() async
    func maintain(_ operation: ProfileMaintenanceOperation) async -> Bool
}
