import Foundation
import LifeTrackerClient
import LifeTrackerDomain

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
            correction: names.contains("journal.correct"), history: names.contains("journal.history"),
            experimentalReply: names.contains("journal.reply.experimental"),
            experimentalAudio: names.contains("journal.audio.experimental"),
            behavior: names.contains("journal.behavior"))
    }
    public func generateJournalReply(id: UUID, revision: Int) async throws -> JournalMessage {
        var request = authorizedRequest(path: "messages/\(id.uuidString)/reply")
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue("\(id.uuidString):\(revision)", forHTTPHeaderField: "Idempotency-Key")
        request.httpBody = try JSONEncoder().encode(["expected_revision": revision])
        return try StateJSON.decoder().decode(JournalMessage.self, from: await send(request))
    }

    public func submitJournalAudio(_ data: Data, commandID: UUID) async throws -> UUID {
        struct Receipt: Decodable { let jobId: UUID }
        let request = journalAudioRequest(data, commandID: commandID)
        return try StateJSON.decoder().decode(Receipt.self, from: await send(request, expectedStatus: 202)).jobId
    }

    func journalAudioRequest(_ data: Data, commandID: UUID) -> URLRequest {
        var request = authorizedRequest(path: "media")
        request.httpMethod = "POST"
        request.httpBody = data
        request.setValue("audio/wav", forHTTPHeaderField: "Content-Type")
        request.setValue(commandID.uuidString, forHTTPHeaderField: "X-Command-ID")
        request.setValue(commandID.uuidString, forHTTPHeaderField: "Idempotency-Key")
        return request
    }

    public func journalTranscription(id: UUID) async throws -> JournalTranscriptionJob {
        try StateJSON.decoder().decode(
            JournalTranscriptionJob.self, from: await send(authorizedRequest(path: "jobs/\(id.uuidString)")))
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
        guard beforeRevision == nil || beforeRevision! > 0 else { throw ClientFailure.invalidResponse }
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
