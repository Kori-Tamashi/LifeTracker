import Foundation

public struct AssessmentRecord: Decodable, Sendable, Identifiable {
    public let id: UUID
    public let revision: Int
    public let metric: StateMetric
    public let score: Double
    public let observedAt: Date
    public let sourceKind: AssessmentSource
    public let status: String
}

public struct AssessmentPage: Decodable, Sendable {
    public let items: [AssessmentRecord]
    public let nextCursor: String?
}

public struct AssessmentValue: Encodable, Sendable {
    public let metric: StateMetric
    public let score: Double

    public init(metric: StateMetric, score: Double) {
        self.metric = metric
        self.score = score
    }
}

public struct DesktopCommand: Codable, Sendable {
    public let id: UUID
    let path: String
    let method: String
    let body: Data

    public static func record(observedAt: Date, values: [AssessmentValue], comment: String) throws -> Self {
        guard (1...4).contains(values.count), Set(values.map(\.metric)).count == values.count,
            values.allSatisfy({ validScore($0.score) }), comment.utf16.count <= 2000
        else { throw LocalAPIError.invalidAssessment }
        struct Body: Encodable {
            let observedAt: Date
            let values: [AssessmentValue]
            let comment: String
        }
        return try Self(
            path: "assessments", method: "POST", payload: Body(observedAt: observedAt, values: values, comment: comment)
        )
    }

    public static func revise(_ record: AssessmentRecord, observedAt: Date, score: Double, reason: String) throws
        -> Self
    {
        guard record.revision > 0, validScore(score), !reason.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
            reason.utf16.count <= 1000
        else { throw LocalAPIError.invalidAssessment }
        struct Body: Encodable {
            let expectedRevision: Int
            let observedAt: Date
            let score: Double
            let reason: String
        }
        return try Self(
            path: "assessments/\(record.id.uuidString)", method: "PATCH",
            payload: Body(expectedRevision: record.revision, observedAt: observedAt, score: score, reason: reason))
    }

    public static func journalText(_ text: String) throws -> Self {
        guard !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
            text.unicodeScalars.count <= 20000
        else { throw LocalAPIError.invalidAssessment }
        struct Body: Encodable { let text: String }
        return try Self(path: "messages", method: "POST", payload: Body(text: text))
    }

    public static func correctJournalMessage(_ target: JournalEditTarget, text: String) throws -> Self {
        guard target.revision > 0, !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
            text.unicodeScalars.count <= 20000, text != target.originalText
        else { throw LocalAPIError.invalidAssessment }
        struct Body: Encodable {
            let expectedRevision: Int
            let text: String
        }
        return try Self(
            path: "messages/\(target.id.uuidString)", method: "PATCH",
            payload: Body(expectedRevision: target.revision, text: text))
    }

    public var isDiaryCorrection: Bool {
        method == "PATCH" && path.hasPrefix("messages/")
            && UUID(uuidString: String(path.dropFirst("messages/".count))) != nil
    }
    public var diaryCorrection: JournalEditTarget? {
        guard isDiaryCorrection, let identity = UUID(uuidString: String(path.dropFirst("messages/".count))) else {
            return nil
        }
        struct Body: Decodable { let expectedRevision: Int }
        guard let value = try? StateJSON.decoder().decode(Body.self, from: body), value.expectedRevision > 0 else {
            return nil
        }
        return JournalEditTarget(id: identity, revision: value.expectedRevision, originalText: nil)
    }
    public var isDiary: Bool { (path == "messages" && method == "POST") || isDiaryCorrection }
    public var diaryText: String? {
        guard isDiary else { return nil }
        struct Body: Decodable { let text: String }
        return try? JSONDecoder().decode(Body.self, from: body).text
    }
    func validateDelivery() throws {
        if isDiaryCorrection && (diaryCorrection == nil || diaryText == nil) { throw LocalAPIError.invalidResponse }
        let assessmentPatch =
            method == "PATCH" && path.hasPrefix("assessments/")
            && UUID(uuidString: String(path.dropFirst("assessments/".count))) != nil
        guard isDiary || (path == "assessments" && method == "POST") || assessmentPatch else {
            throw LocalAPIError.invalidResponse
        }
    }

    private enum CodingKeys: String, CodingKey { case format, command, id, path, method, body }
    private struct StoredCommand: Codable {
        let id: UUID
        let path: String
        let method: String
        let body: Data
    }
    public init(from decoder: Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        let version = try values.decodeIfPresent(Int.self, forKey: .format)
        if values.contains(.format) && version == nil { throw LocalAPIError.invalidResponse }
        let stored: StoredCommand
        if version != nil {
            guard version == 2 || version == 3 else { throw LocalAPIError.invalidResponse }
            stored = try values.decode(StoredCommand.self, forKey: .command)
        } else {
            stored = try StoredCommand(from: decoder)
        }
        id = stored.id
        path = stored.path
        method = stored.method
        body = stored.body
        guard
            (version == nil && !isDiary) || (version == 2 && isDiary && !isDiaryCorrection)
                || (version == 3 && isDiaryCorrection)
        else { throw LocalAPIError.invalidResponse }
        try validateDelivery()
    }
    public func encode(to encoder: Encoder) throws {
        let stored = StoredCommand(id: id, path: path, method: method, body: body)
        if isDiary {
            var values = encoder.container(keyedBy: CodingKeys.self)
            try values.encode(isDiaryCorrection ? 3 : 2, forKey: .format)
            try values.encode(stored, forKey: .command)
        } else {
            try stored.encode(to: encoder)
        }
    }

    private init<T: Encodable>(path: String, method: String, payload: T) throws {
        let encoder = JSONEncoder()
        encoder.keyEncodingStrategy = .convertToSnakeCase
        encoder.dateEncodingStrategy = .iso8601
        body = try encoder.encode(payload)
        self.path = path
        self.method = method
        id = UUID()
    }

    private static func validScore(_ value: Double) -> Bool {
        value.isFinite && (0...10).contains(value) && (value * 2).rounded() == value * 2
    }
}

public struct AssessmentReceipt: Decodable, Sendable {
    public let commandId: UUID
    public let status: String
}

// Existing assessment envelopes remain readable; diary envelopes use an explicit version and fail closed in older clients.
public typealias AssessmentCommand = DesktopCommand
public protocol DeliveryServicing: Sendable {
    func submit(_ command: DesktopCommand) async throws -> AssessmentReceipt
}

public protocol AssessmentServicing: DeliveryServicing {
    func history(cursor: String?) async throws -> AssessmentPage
}

extension LocalAPIClient: AssessmentServicing {
    func mutationRequest(_ command: AssessmentCommand) -> URLRequest {
        var request = authorizedRequest(path: command.path)
        request.httpMethod = command.method
        request.httpBody = command.body
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue(command.id.uuidString, forHTTPHeaderField: "Idempotency-Key")
        request.setValue(command.id.uuidString, forHTTPHeaderField: "X-Command-ID")
        return request
    }

    public func submit(_ command: AssessmentCommand) async throws -> AssessmentReceipt {
        try command.validateDelivery()
        let data = try await send(mutationRequest(command))
        let receipt = try StateJSON.decoder().decode(AssessmentReceipt.self, from: data)
        guard receipt.commandId == command.id, receipt.status == "completed" else {
            throw LocalAPIError.invalidResponse
        }
        return receipt
    }

    func historyRequest(cursor: String?) -> URLRequest {
        var request = authorizedRequest(path: "assessments")
        var components = URLComponents(url: request.url!, resolvingAgainstBaseURL: false)!
        components.queryItems = [URLQueryItem(name: "limit", value: "50")]
        if let cursor { components.queryItems!.append(URLQueryItem(name: "cursor", value: cursor)) }
        request.url = components.url
        return request
    }

    public func history(cursor: String? = nil) async throws -> AssessmentPage {
        try StateJSON.decoder().decode(AssessmentPage.self, from: await send(historyRequest(cursor: cursor)))
    }
}
