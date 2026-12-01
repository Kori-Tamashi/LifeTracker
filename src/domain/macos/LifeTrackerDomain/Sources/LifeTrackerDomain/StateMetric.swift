import Foundation

public enum StateMetric: String, Codable, CaseIterable, Sendable, Identifiable {
    public var id: String { rawValue }
    case energy, mood, anxiety
    case physicalWellbeing = "physical_wellbeing"
}

public enum AssessmentSource: String, Decodable, Sendable {
    case selfReport = "self_report"
    case aiEstimate = "ai_estimate"
    case unknown
}

public enum BalanceLevel: String, Decodable, Sendable {
    case undefined, attention, satisfactory, good, excellent
}
