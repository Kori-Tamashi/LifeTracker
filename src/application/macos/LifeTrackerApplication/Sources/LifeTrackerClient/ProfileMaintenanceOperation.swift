import Foundation
import LifeTrackerDomain

public enum ProfileMaintenanceOperation: Sendable {
    case backup(source: URL, destination: URL)
    case daily(source: URL, catalog: URL)
    case verify(backup: URL)
    case restore(backup: URL, destination: URL)

}

public enum ProfileMaintenanceError: Error { case operationFailed }
