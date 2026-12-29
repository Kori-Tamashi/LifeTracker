import Foundation

public struct BehaviorPatternSummary: Decodable, Sendable, Identifiable {
    public let id: UUID
    public let title: String
    public let revision: Int
    public let evidenceCount: Int
}
public struct BehaviorPatternAssessment: Decodable, Sendable {
    public let status: String
    public let confidence: String
    public let independentEpisodes: Int
    public let calendarDays: Int
    public let hasContradictions: Bool
}
public struct BehaviorEvidenceRecord: Decodable, Sendable, Identifiable {
    public var id: UUID { extractionId }
    public let extractionId: UUID
    public let episodeId: UUID
    public let messageId: UUID
    public let messageRevision: Int
    public let currentMessageRevision: Int
    public let description: String
    public let quote: String
    public let occurredOn: String
    public let relation: String
    public let occurred: Bool
    public let isStale: Bool
    public let exclusionReason: String?
}
public struct BehaviorPatternRecord: Decodable, Sendable, Identifiable {
    public let id: UUID
    public let title: String
    public let revision: Int
    public let assessment: BehaviorPatternAssessment
    public let evidence: [BehaviorEvidenceRecord]
}

public enum BehaviorCalendar {
    public static let timeZone = TimeZone(secondsFromGMT: 3 * 3600)!
    public static func day(_ date: Date) -> String {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = timeZone
        let values = calendar.dateComponents([.year, .month, .day], from: date)
        return String(format: "%04d-%02d-%02d", values.year!, values.month!, values.day!)
    }
    public static func date(_ day: String) -> Date? {
        guard day.utf8.count == 10, day.utf8.allSatisfy({ "0123456789-".utf8.contains($0) }) else { return nil }
        let parts = day.split(separator: "-")
        guard parts.count == 3, let year = Int(parts[0]), (1...9999).contains(year),
            let month = Int(parts[1]), let value = Int(parts[2])
        else { return nil }
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = timeZone
        guard let date = calendar.date(from: DateComponents(year: year, month: month, day: value)),
            self.day(date) == day
        else { return nil }
        return date
    }
}

public struct BehaviorEvidenceDraft: Codable, Sendable {
    public let patternId: UUID?
    public let expectedPatternRevision: Int?
    public let title: String?
    public let messageId: UUID
    public let expectedMessageRevision: Int
    public let extractionId: UUID?
    public let description: String
    public let quote: String
    public let occurredOn: String
    public let episodeId: UUID?
    public let occurred: Bool
    public let contradicts: Bool

    public init(
        patternId: UUID?, expectedPatternRevision: Int?, title: String?, messageId: UUID,
        expectedMessageRevision: Int, extractionId: UUID?, description: String, quote: String,
        occurredOn: String, episodeId: UUID?, occurred: Bool, contradicts: Bool
    ) {
        self.patternId = patternId
        self.expectedPatternRevision = expectedPatternRevision
        self.title = title
        self.messageId = messageId
        self.expectedMessageRevision = expectedMessageRevision
        self.extractionId = extractionId
        self.description = description
        self.quote = quote
        self.occurredOn = occurredOn
        self.episodeId = episodeId
        self.occurred = occurred
        self.contradicts = contradicts
    }

    public func validate() throws {
        let empty = UUID(uuidString: "00000000-0000-0000-0000-000000000000")!
        guard messageId != empty, expectedMessageRevision > 0, patternId != empty,
            extractionId != empty, episodeId != empty, BehaviorCalendar.date(occurredOn) != nil,
            !description.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
            description.unicodeScalars.count <= 500, !quote.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
            quote.unicodeScalars.count <= 1000
        else { throw ClientFailure.invalidAssessment }
        if patternId == nil {
            guard expectedPatternRevision == nil, extractionId == nil, let title,
                !title.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty, title.unicodeScalars.count <= 120,
                title.rangeOfCharacter(from: .controlCharacters) == nil
            else { throw ClientFailure.invalidAssessment }
        } else {
            guard title == nil, let revision = expectedPatternRevision, revision > 0 else {
                throw ClientFailure.invalidAssessment
            }
        }
    }
}

public protocol BehaviorPatternServicing: Sendable {
    func behaviorPatterns() async throws -> [BehaviorPatternSummary]
    func behaviorPattern(id: UUID) async throws -> BehaviorPatternRecord
    func behaviorSource(id: UUID) async throws -> JournalMessage
}
