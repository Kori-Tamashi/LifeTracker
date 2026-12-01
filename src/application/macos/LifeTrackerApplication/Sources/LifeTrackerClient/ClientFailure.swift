import LifeTrackerDomain

public enum DeliveryRejection: Sendable { case revisionConflict, invalidInput }

/// Application failures are independent of HTTP status codes and transport implementation.
public enum ClientFailure: Error, Sendable {
    case invalidLocalEndpoint
    case missingCredential
    case invalidAssessment
    case rejected(DeliveryRejection)
    case invalidResponse
    case unavailable
}
