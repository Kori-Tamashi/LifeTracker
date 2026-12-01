import Foundation
import Testing

@testable import LifeTrackerClient
@testable import LifeTrackerDomain

/// Builder for malformed durable envelopes; production factories remain the path for valid commands.
private struct EnvelopeBuilder {
    var format: Any? = 3
    var path = "messages/11111111-1111-4111-8111-111111111111"
    var method = "PATCH"
    var payload = Data(#"{"expected_revision":1,"text":"new"}"#.utf8)
    func data() throws -> Data {
        let command: [String: Any] = [
            "id": "22222222-2222-4222-8222-222222222222",
            "path": path, "method": method, "body": payload.base64EncodedString(),
        ]
        var value: [String: Any] = command
        if let format { value = ["format": format, "command": command] }
        return try JSONSerialization.data(withJSONObject: value)
    }
}

private struct LegacyJournalService: JournalServicing {
    func journalTextAvailable() async throws -> Bool { true }
    func journalMessages(cursor: String?) async throws -> JournalMessagePage {
        JournalMessagePage(items: [], nextCursor: nil)
    }
}

struct CommandContractTests {
    @Test func assessmentAndRevisionRemainReadableInLegacyEnvelope() throws {
        let command = try CommandMother.assessment()
        #expect(
            !command.isDiary && !command.isDiaryCorrection && command.diaryCorrection == nil && command.diaryText == nil
        )
        let encoded = try JSONEncoder().encode(command)
        let value = try #require(JSONSerialization.jsonObject(with: encoded) as? [String: Any])
        #expect(value["format"] == nil)
        let restored = try JSONDecoder().decode(DesktopCommand.self, from: encoded)
        #expect(restored.id == command.id && restored.body == command.body)
        let record = AssessmentRecord(
            id: UUID(), revision: 3, metric: .mood, score: 8,
            observedAt: .now, sourceKind: .selfReport, status: "accepted")
        let revision = try DesktopCommand.revise(
            record, observedAt: record.observedAt, score: 7.5, reason: "Correction")
        #expect(revision.method == "PATCH" && revision.path.hasSuffix(record.id.uuidString))
        #expect(try JSONDecoder().decode(DesktopCommand.self, from: JSONEncoder().encode(revision)).id == revision.id)
        for reason in [" ", String(repeating: "a", count: 1001)] {
            #expect(throws: ClientFailure.self) {
                try DesktopCommand.revise(record, observedAt: .now, score: 8, reason: reason)
            }
        }
        #expect(throws: ClientFailure.self) {
            try DesktopCommand.revise(record, observedAt: .now, score: 10.5, reason: "Bad score")
        }
    }

    @Test func diaryEnvelopesKeepVersionIdentityUnicodeAndCorrectionTarget() throws {
        let text = String(repeating: "🪴", count: 20000)
        let created = try DesktopCommand.journalText(text)
        let target = JournalEditTarget(id: UUID(), revision: 2, originalText: "old")
        let corrected = try DesktopCommand.correctJournalMessage(target, text: "updated")
        for command in [created, corrected] {
            let bytes = try JSONEncoder().encode(command)
            let restored = try JSONDecoder().decode(DesktopCommand.self, from: bytes)
            #expect(restored.id == command.id && restored.body == command.body && restored.isDiary)
            #expect(restored.diaryText == command.diaryText)
            let value = try #require(JSONSerialization.jsonObject(with: bytes) as? [String: Any])
            #expect(value["format"] as? Int == (command.isDiaryCorrection ? 3 : 2))
        }
        #expect(created.diaryCorrection == nil)
        #expect(corrected.diaryCorrection?.id == target.id && corrected.diaryCorrection?.revision == 2)
        #expect(corrected.diaryCorrection?.originalText == nil)
        for invalid in [" ", text + "x"] {
            #expect(throws: ClientFailure.self) { try DesktopCommand.journalText(invalid) }
            #expect(throws: ClientFailure.self) { try DesktopCommand.correctJournalMessage(target, text: invalid) }
        }
        #expect(throws: ClientFailure.self) { try DesktopCommand.correctJournalMessage(target, text: "old") }
        #expect(throws: ClientFailure.self) {
            try DesktopCommand.correctJournalMessage(
                JournalEditTarget(id: target.id, revision: 0, originalText: nil), text: "new")
        }
    }

    @Test func unknownMismatchedOrIncompleteEnvelopeFailsClosed() throws {
        var cases: [EnvelopeBuilder] = []
        var unknown = EnvelopeBuilder()
        unknown.format = 99
        cases.append(unknown)
        var null = EnvelopeBuilder()
        null.format = NSNull()
        cases.append(null)
        var unversioned = EnvelopeBuilder()
        unversioned.format = nil
        cases.append(unversioned)
        var wrongVersion = EnvelopeBuilder()
        wrongVersion.format = 2
        cases.append(wrongVersion)
        var path = EnvelopeBuilder()
        path.path = "../../secrets"
        cases.append(path)
        var method = EnvelopeBuilder()
        method.method = "DELETE"
        cases.append(method)
        var missingText = EnvelopeBuilder()
        missingText.payload = Data(#"{"expected_revision":1}"#.utf8)
        cases.append(missingText)
        var invalidRevision = EnvelopeBuilder()
        invalidRevision.payload = Data(#"{"expected_revision":0,"text":"new"}"#.utf8)
        cases.append(invalidRevision)
        var invalidBody = EnvelopeBuilder()
        invalidBody.payload = Data("invalid".utf8)
        cases.append(invalidBody)
        var malformedId = EnvelopeBuilder()
        malformedId.path = "messages/not-an-id"
        cases.append(malformedId)
        for value in cases {
            #expect(throws: (any Error).self) { try JSONDecoder().decode(DesktopCommand.self, from: value.data()) }
        }
    }

    @Test func scoreAndCommentBoundariesAreValidatedBeforeDelivery() throws {
        #expect(
            try DesktopCommand.record(
                observedAt: .now, values: [.init(metric: .mood, score: 0)], comment: String(repeating: "a", count: 2000)
            ).method == "POST")
        #expect(
            try DesktopCommand.record(observedAt: .now, values: [.init(metric: .mood, score: 10)], comment: "").method
                == "POST")
        for score in [-0.5, 10.5, Double.infinity, -Double.infinity] {
            #expect(throws: ClientFailure.self) {
                try DesktopCommand.record(observedAt: .now, values: [.init(metric: .mood, score: score)], comment: "")
            }
        }
        #expect(throws: ClientFailure.self) {
            try DesktopCommand.record(
                observedAt: .now, values: [.init(metric: .mood, score: 8)], comment: String(repeating: "a", count: 2001)
            )
        }
    }

    @Test func legacyServiceAdvertisesOnlyImplementedFeatures() async throws {
        let service = LegacyJournalService()
        let support = try await service.journalSupport()
        #expect(support.text && !support.correction && !support.history)
        await #expect(throws: ClientFailure.self) { try await service.journalMessage(id: UUID()) }
        await #expect(throws: ClientFailure.self) { try await service.journalHistory(id: UUID(), beforeRevision: nil) }
    }

    @Test func datesRejectInvalidTimestampAndDomainIdentityStaysStable() throws {
        #expect(throws: (any Error).self) {
            try CurrentState.decode(
                Data(
                    #"{"metrics":[],"balance":null,"level":"undefined","computed_at":"invalid","valid_until":null,"rule_version":"state-v1"}"#
                        .utf8))
        }
        for metric in StateMetric.allCases { #expect(metric.id == metric.rawValue) }
    }
}
