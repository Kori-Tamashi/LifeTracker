import Foundation
import LifeTrackerDomain

public protocol CurrentStateLoading: Sendable {
    func currentState() async throws -> CurrentState
}
