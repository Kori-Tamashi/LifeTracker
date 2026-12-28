import Foundation
import LifeTrackerClient
import LifeTrackerDomain

extension LocalAPIClient: BehaviorPatternServicing {
    public func behaviorPatterns() async throws -> [BehaviorPatternSummary] {
        try StateJSON.decoder().decode(
            [BehaviorPatternSummary].self,
            from: await send(authorizedRequest(path: "behavior-patterns")))
    }
    public func behaviorPattern(id: UUID) async throws -> BehaviorPatternRecord {
        let record = try StateJSON.decoder().decode(
            BehaviorPatternRecord.self,
            from: await send(authorizedRequest(path: "behavior-patterns/\(id.uuidString)")))
        guard record.id == id, record.revision > 0 else { throw ClientFailure.invalidResponse }
        return record
    }
    public func behaviorSource(id: UUID) async throws -> JournalMessage {
        let source = try await journalMessage(id: id)
        guard source.id == id, source.role == "owner", source.revision > 0 else { throw ClientFailure.invalidResponse }
        return source
    }
}
