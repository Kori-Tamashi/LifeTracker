import Foundation

public struct JournalMessage: Decodable, Sendable, Identifiable {
    public let id: UUID
    public let conversationId: UUID
    public let revision: Int
    public let role: String
    public let text: String
    public let recordedAt: Date
}
public struct JournalMessagePage: Decodable, Sendable {
    public let items: [JournalMessage]
    public let nextCursor: String?
}
public struct JournalEditTarget: Sendable, Identifiable {
    public let id: UUID
    public let revision: Int
    public let originalText: String?
}
public struct JournalTextVersion: Decodable, Sendable, Identifiable {
    public var id: Int { revision }
    public let revision: Int
    public let text: String
    public let savedAt: Date
}
public struct JournalTextHistoryPage: Decodable, Sendable {
    public let messageId: UUID
    public let items: [JournalTextVersion]
    public let nextBeforeRevision: Int?
}
public struct JournalSupport: Sendable {
    public let text: Bool
    public let correction: Bool
    public let history: Bool
    public init(text: Bool, correction: Bool, history: Bool) {
        self.text = text
        self.correction = correction
        self.history = history
    }
}
public protocol JournalServicing: Sendable {
    func journalTextAvailable() async throws -> Bool
    func journalMessages(cursor: String?) async throws -> JournalMessagePage
    func journalCorrectionAvailable() async throws -> Bool
    func journalMessage(id: UUID) async throws -> JournalMessage
    func journalHistoryAvailable() async throws -> Bool
    func journalHistory(id: UUID, beforeRevision: Int?) async throws -> JournalTextHistoryPage
    func journalSupport() async throws -> JournalSupport
}
extension JournalServicing {
    public func journalCorrectionAvailable() async throws -> Bool { false }
    public func journalMessage(id: UUID) async throws -> JournalMessage { throw LocalAPIError.invalidResponse }
    public func journalHistoryAvailable() async throws -> Bool { false }
    public func journalHistory(id: UUID, beforeRevision: Int?) async throws -> JournalTextHistoryPage {
        throw LocalAPIError.invalidResponse
    }
    public func journalSupport() async throws -> JournalSupport {
        try await JournalSupport(
            text: journalTextAvailable(), correction: journalCorrectionAvailable(), history: journalHistoryAvailable())
    }
}

extension LocalAPIClient: JournalServicing {
    public func journalTextAvailable() async throws -> Bool {
        try await journalCapabilities(["journal.text", "journal.feed"])
    }
    public func journalCorrectionAvailable() async throws -> Bool {
        try await journalCapabilities(["journal.correct"])
    }
    public func journalHistoryAvailable() async throws -> Bool { try await journalCapabilities(["journal.history"]) }
    public func journalSupport() async throws -> JournalSupport {
        let names = try await journalEnabledCapabilities()
        return JournalSupport(
            text: names.contains("journal.text") && names.contains("journal.feed"),
            correction: names.contains("journal.correct"), history: names.contains("journal.history"))
    }
    private func journalCapabilities(_ names: [String]) async throws -> Bool {
        let enabled = try await journalEnabledCapabilities()
        return names.allSatisfy { enabled.contains($0) }
    }
    private func journalEnabledCapabilities() async throws -> Set<String> {
        struct Capability: Decodable {
            let name: String
            let status: String
        }
        struct Capabilities: Decodable { let items: [Capability] }
        let response = try JSONDecoder().decode(
            Capabilities.self, from: await send(authorizedRequest(path: "capabilities")))
        return Set(response.items.filter { $0.status == "enabled" }.map(\.name))
    }
    func journalMessagesRequest(cursor: String?) -> URLRequest {
        var request = authorizedRequest(path: "messages")
        var components = URLComponents(url: request.url!, resolvingAgainstBaseURL: false)!
        components.queryItems = [URLQueryItem(name: "limit", value: "25")]
        if let cursor { components.queryItems!.append(URLQueryItem(name: "cursor", value: cursor)) }
        request.url = components.url
        return request
    }
    public func journalMessages(cursor: String? = nil) async throws -> JournalMessagePage {
        try StateJSON.decoder().decode(
            JournalMessagePage.self, from: await send(journalMessagesRequest(cursor: cursor)))
    }
    public func journalMessage(id: UUID) async throws -> JournalMessage {
        try StateJSON.decoder().decode(
            JournalMessage.self,
            from: await send(authorizedRequest(path: "messages/\(id.uuidString)")))
    }
    func journalHistoryRequest(id: UUID, beforeRevision: Int?) throws -> URLRequest {
        guard beforeRevision == nil || beforeRevision! > 0 else { throw LocalAPIError.invalidResponse }
        var request = authorizedRequest(path: "messages/\(id.uuidString)/history")
        var components = URLComponents(url: request.url!, resolvingAgainstBaseURL: false)!
        components.queryItems = [URLQueryItem(name: "limit", value: "25")]
        if let beforeRevision {
            components.queryItems!.append(URLQueryItem(name: "before_revision", value: String(beforeRevision)))
        }
        request.url = components.url
        return request
    }
    public func journalHistory(id: UUID, beforeRevision: Int?) async throws -> JournalTextHistoryPage {
        try StateJSON.decoder().decode(
            JournalTextHistoryPage.self,
            from: await send(journalHistoryRequest(id: id, beforeRevision: beforeRevision)))
    }
}
