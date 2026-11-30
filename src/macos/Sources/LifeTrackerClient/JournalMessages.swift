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
public protocol JournalServicing: Sendable {
    func journalTextAvailable() async throws -> Bool
    func journalMessages(cursor: String?) async throws -> JournalMessagePage
    func journalCorrectionAvailable() async throws -> Bool
    func journalMessage(id: UUID) async throws -> JournalMessage
}
extension JournalServicing {
    public func journalCorrectionAvailable() async throws -> Bool { false }
    public func journalMessage(id: UUID) async throws -> JournalMessage { throw LocalAPIError.invalidResponse }
}

extension LocalAPIClient: JournalServicing {
    public func journalTextAvailable() async throws -> Bool {
        try await journalCapabilities(["journal.text", "journal.feed"])
    }
    public func journalCorrectionAvailable() async throws -> Bool {
        try await journalCapabilities(["journal.correct"])
    }
    private func journalCapabilities(_ names: [String]) async throws -> Bool {
        struct Capability: Decodable {
            let name: String
            let status: String
        }
        struct Capabilities: Decodable { let items: [Capability] }
        let response = try JSONDecoder().decode(
            Capabilities.self, from: await send(authorizedRequest(path: "capabilities")))
        return names.allSatisfy { name in
            response.items.contains { $0.name == name && $0.status == "enabled" }
        }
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
}
