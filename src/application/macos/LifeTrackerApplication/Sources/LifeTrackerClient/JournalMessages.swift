import Foundation
import LifeTrackerDomain

public struct JournalSavedReply: Decodable, Sendable {
    public let id: UUID
    public let text: String
    public let recordedAt: Date
}

public struct JournalMessage: Decodable, Sendable, Identifiable {
    public let id: UUID
    public let conversationId: UUID
    public let revision: Int
    public let role: String
    public let text: String
    public let recordedAt: Date
    public let savedReply: JournalSavedReply?
}
public struct JournalMessagePage: Decodable, Sendable {
    public let items: [JournalMessage]
    public let nextCursor: String?
}
public struct JournalEditTarget: Sendable, Identifiable {
    public let id: UUID
    public let revision: Int
    public let originalText: String?
    public init(id: UUID, revision: Int, originalText: String?) {
        self.id = id
        self.revision = revision
        self.originalText = originalText
    }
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
    public let experimentalReply: Bool
    public let experimentalAudio: Bool
    public let behavior: Bool
    public init(
        text: Bool, correction: Bool, history: Bool, experimentalReply: Bool = false, experimentalAudio: Bool = false,
        behavior: Bool = false
    ) {
        self.text = text
        self.correction = correction
        self.history = history
        self.experimentalReply = experimentalReply
        self.experimentalAudio = experimentalAudio
        self.behavior = behavior
    }
}
public struct JournalTranscriptionJob: Decodable, Sendable {
    public let state: String
    public let outcome: String?
    public let transcript: String?
}

@MainActor
public protocol PendingJournalTranscriptionStore {
    func load() throws -> UUID?
    func store(_ id: UUID?) throws
}

public protocol JournalServicing: Sendable {
    func journalTextAvailable() async throws -> Bool
    func journalMessages(cursor: String?) async throws -> JournalMessagePage
    func journalCorrectionAvailable() async throws -> Bool
    func journalMessage(id: UUID) async throws -> JournalMessage
    func journalHistoryAvailable() async throws -> Bool
    func journalHistory(id: UUID, beforeRevision: Int?) async throws -> JournalTextHistoryPage
    func generateJournalReply(id: UUID, revision: Int) async throws -> JournalMessage
    func submitJournalAudio(_ data: Data, commandID: UUID) async throws -> UUID
    func journalTranscription(id: UUID) async throws -> JournalTranscriptionJob
    func journalSupport() async throws -> JournalSupport
}
extension JournalServicing {
    public func submitJournalAudio(_ data: Data, commandID: UUID) async throws -> UUID {
        throw ClientFailure.invalidResponse
    }
    public func journalTranscription(id: UUID) async throws -> JournalTranscriptionJob {
        throw ClientFailure.invalidResponse
    }

    public func generateJournalReply(id: UUID, revision: Int) async throws -> JournalMessage {
        throw ClientFailure.invalidResponse
    }
    public func journalCorrectionAvailable() async throws -> Bool { false }
    public func journalMessage(id: UUID) async throws -> JournalMessage { throw ClientFailure.invalidResponse }
    public func journalHistoryAvailable() async throws -> Bool { false }
    public func journalHistory(id: UUID, beforeRevision: Int?) async throws -> JournalTextHistoryPage {
        throw ClientFailure.invalidResponse
    }
    public func journalSupport() async throws -> JournalSupport {
        try await JournalSupport(
            text: journalTextAvailable(), correction: journalCorrectionAvailable(), history: journalHistoryAvailable())
    }
}
