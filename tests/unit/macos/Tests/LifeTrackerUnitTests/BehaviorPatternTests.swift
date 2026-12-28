import Foundation
import Testing

@testable import LifeTrackerClient
@testable import LifeTrackerPresentation

private enum BehaviorMother {
    static let message = UUID()
    static func draft(day: String = "2026-12-20", quote: String = "Гулял", title: String = "Прогулки")
        -> BehaviorEvidenceDraft
    {
        BehaviorEvidenceDraft(
            patternId: nil, expectedPatternRevision: nil, title: title,
            messageId: message, expectedMessageRevision: 2, extractionId: nil,
            description: "Прогулка", quote: quote, occurredOn: day, episodeId: nil, occurred: true, contradicts: false)
    }
}

struct BehaviorPatternTests {
    @Test func durableCommandPreservesIdentityAndExactBody() throws {
        let command = try DesktopCommand.behaviorEvidence(BehaviorMother.draft())
        let data = try JSONEncoder().encode(command)
        let json = try #require(JSONSerialization.jsonObject(with: data) as? [String: Any])
        #expect(json["format"] as? Int == 4)
        let replay = try JSONDecoder().decode(DesktopCommand.self, from: data)
        #expect(replay.id == command.id && replay.body == command.body)
        #expect(replay.behaviorEvidenceDraft?.expectedMessageRevision == 2)
        #expect(replay.behaviorEvidenceDraft?.quote == "Гулял")
        #expect(command.path == "behavior-patterns/evidence" && command.method == "POST")
        for version in [2, 3] {
            var old = json
            old["format"] = version
            let wrong = try JSONSerialization.data(withJSONObject: old)
            #expect(throws: (any Error).self) { try JSONDecoder().decode(DesktopCommand.self, from: wrong) }
        }
    }

    @Test(arguments: ["2026-02-30", "2026-2-03", "2026-13-01", "0000-01-01", "2026/12/20"])
    func invalidOccurrenceDateIsRefused(_ day: String) {
        #expect(BehaviorCalendar.date(day) == nil)
        #expect(throws: (any Error).self) { try BehaviorMother.draft(day: day).validate() }
    }

    @Test func dayUsesMoscowCalendarAndQuoteBoundsAreChecked() throws {
        let instant = try #require(ISO8601DateFormatter().date(from: "2026-12-19T21:30:00Z"))
        #expect(BehaviorCalendar.day(instant) == "2026-12-20")
        #expect(BehaviorCalendar.date("2024-02-29") != nil)
        #expect(throws: (any Error).self) { try BehaviorMother.draft(quote: " ").validate() }
        #expect(throws: (any Error).self) { try BehaviorMother.draft(title: "bad\nname").validate() }
        #expect(throws: (any Error).self) {
            try BehaviorMother.draft(quote: String(repeating: "x", count: 1001)).validate()
        }
    }

    @Test @MainActor func uncertainConfirmationSurvivesRestartAndReplaysExactCommand() async throws {
        let journal = MemoryPendingJournal()
        let service = DeliveryServiceFixture([.unavailable, .completed])
        let delivery = try PendingDelivery(service: service, journal: journal)
        let command = try DesktopCommand.behaviorEvidence(BehaviorMother.draft())
        #expect(!(await delivery.save(command)))
        #expect(journal.command?.id == command.id)
        let restarted = try PendingDelivery(service: service, journal: journal)
        #expect(await restarted.retrySave())
        let sent = await service.commands
        #expect(sent.count == 2 && sent[0].body == sent[1].body && sent[0].id == sent[1].id)
        #expect(journal.command == nil && restarted.savedCount == 1)
    }
}

private actor BehaviorServiceFixture: BehaviorPatternServicing {
    let source: JournalMessage
    let pattern: BehaviorPatternRecord
    var fails = false
    init(source: JournalMessage, pattern: BehaviorPatternRecord) {
        self.source = source
        self.pattern = pattern
    }
    func setFailure(_ value: Bool) { fails = value }
    func behaviorPatterns() throws -> [BehaviorPatternSummary] {
        if fails { throw ClientFailure.unavailable }
        return [
            BehaviorPatternSummary(
                id: pattern.id, title: pattern.title, revision: pattern.revision, evidenceCount: pattern.evidence.count)
        ]
    }
    func behaviorPattern(id: UUID) throws -> BehaviorPatternRecord {
        if fails { throw ClientFailure.unavailable }
        return pattern
    }
    func behaviorSource(id: UUID) throws -> JournalMessage {
        if fails { throw ClientFailure.unavailable }
        return source
    }
}

struct BehaviorWorkspaceTests {
    private func fixture() -> (JournalMessage, BehaviorPatternRecord, BehaviorServiceFixture) {
        let source = JournalMessage(
            id: UUID(), conversationId: UUID(), revision: 3, role: "owner",
            text: "Гулял в парке", recordedAt: .now, savedReply: nil)
        let evidence = BehaviorEvidenceRecord(
            extractionId: UUID(), episodeId: UUID(), messageId: source.id,
            messageRevision: 1, currentMessageRevision: 3, description: "Прогулка", quote: "Старая цитата",
            occurredOn: "2026-12-20", relation: "contradicts", occurred: false, isStale: true,
            exclusionReason: "ineligible_claim")
        let pattern = BehaviorPatternRecord(
            id: UUID(), title: "Прогулки", revision: 2,
            assessment: BehaviorPatternAssessment(
                status: "insufficient_evidence", confidence: "low",
                independentEpisodes: 0, calendarDays: 0, hasContradictions: false), evidence: [evidence])
        return (source, pattern, BehaviorServiceFixture(source: source, pattern: pattern))
    }

    @Test @MainActor func confirmsTheFreshSourceAndRetriesPersistedCommand() async throws {
        let (source, _, service) = fixture()
        let transport = DeliveryServiceFixture([.unavailable, .completed])
        let journal = MemoryPendingJournal()
        let delivery = try PendingDelivery(service: transport, journal: journal)
        let workspace = BehaviorWorkspace(service: service, delivery: delivery)
        await workspace.begin(source)
        #expect(workspace.editorSource?.revision == 3 && !workspace.canSubmit)
        workspace.title = "Прогулки"
        workspace.eventDescription = "Прогулка в парке"
        #expect(workspace.canSubmit)
        await workspace.submit()
        #expect(!workspace.canSubmit && workspace.error != nil)
        #expect(journal.command?.behaviorEvidenceDraft?.expectedMessageRevision == 3)
        await workspace.retry()
        #expect(workspace.editorSource == nil && workspace.patterns.count == 1)
        #expect(delivery.pending == nil)
        let sent = await transport.commands
        #expect(sent.count == 2 && sent[0].id == sent[1].id && sent[0].body == sent[1].body)
    }

    @Test @MainActor func editingStaleEvidencePreservesIdentityAndUsesCurrentSource() async throws {
        let (source, pattern, service) = fixture()
        let transport = DeliveryServiceFixture()
        let delivery = try PendingDelivery(service: transport, journal: MemoryPendingJournal())
        let workspace = BehaviorWorkspace(service: service, delivery: delivery)
        let evidence = try #require(pattern.evidence.first)
        await workspace.beginEditing(evidence, in: pattern)
        #expect(workspace.quote == source.text && workspace.selectedId == pattern.id)
        #expect(workspace.occurred == false && workspace.contradicts)
        #expect(workspace.episodes.count == 1 && !workspace.fixedEpisodeDate)
        workspace.chooseEpisode(evidence.episodeId)
        #expect(BehaviorCalendar.day(workspace.occurrenceDate) == evidence.occurredOn)
        await workspace.showSource(evidence)
        #expect(workspace.sourceToShow?.id == source.id)
        await workspace.submit()
        let sent = try #require(await transport.commands.first?.behaviorEvidenceDraft)
        #expect(sent.extractionId == evidence.extractionId && sent.episodeId == evidence.episodeId)
        #expect(sent.expectedPatternRevision == 2 && sent.expectedMessageRevision == 3)
        #expect(sent.title == nil && sent.quote == source.text)
        await workspace.select(pattern.id)
        #expect(workspace.selected?.id == pattern.id)
        await workspace.select(nil)
        #expect(workspace.selected == nil && workspace.selectedId == nil)
        workspace.closeEditor()
        #expect(workspace.editorSource == nil)
    }

    @Test @MainActor func failedRefreshDoesNotRetainAnActiveAssessmentOrEditor() async throws {
        let (source, pattern, service) = fixture()
        let delivery = try PendingDelivery(service: DeliveryServiceFixture(), journal: MemoryPendingJournal())
        let workspace = BehaviorWorkspace(service: service, delivery: delivery)
        await workspace.begin(source)
        await workspace.select(pattern.id)
        #expect(workspace.selected?.id == pattern.id)
        await service.setFailure(true)
        await workspace.refresh()
        #expect(workspace.selected == nil && workspace.patterns.isEmpty && workspace.error != nil)
        await workspace.begin(source)
        #expect(workspace.editorSource == nil && !workspace.canSubmit)
        await workspace.select(pattern.id)
        #expect(workspace.selected == nil)
        await workspace.showSource(try #require(pattern.evidence.first))
        #expect(workspace.error != nil)
        await workspace.beginEditing(try #require(pattern.evidence.first), in: pattern)
        #expect(workspace.editorSource == nil)
    }
}
