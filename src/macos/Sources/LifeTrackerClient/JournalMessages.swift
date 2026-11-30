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
public protocol JournalServicing: Sendable {
    func journalTextAvailable() async throws -> Bool
    func journalMessages(cursor: String?) async throws -> JournalMessagePage
}

extension LocalAPIClient: JournalServicing {
    public func journalTextAvailable() async throws -> Bool {
        struct Capability: Decodable {
            let name: String
            let status: String
        }
        struct Capabilities: Decodable { let items: [Capability] }
        let response = try JSONDecoder().decode(
            Capabilities.self, from: await send(authorizedRequest(path: "capabilities")))
        return ["journal.text", "journal.feed"].allSatisfy { name in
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
}
