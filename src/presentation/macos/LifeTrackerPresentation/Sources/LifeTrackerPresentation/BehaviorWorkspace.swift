import Foundation
import LifeTrackerClient
import Observation

@MainActor @Observable
public final class BehaviorWorkspace {
    public private(set) var patterns: [BehaviorPatternSummary] = []
    public private(set) var selected: BehaviorPatternRecord?
    public private(set) var selectedId: UUID?
    public private(set) var loading = false
    public private(set) var error: String?
    public private(set) var editorSource: JournalMessage?
    public var sourceToShow: JournalMessage?
    public var title = ""
    public var eventDescription = ""
    public var quote = ""
    public var occurrenceDate = Date()
    public var episodeId: UUID?
    public var occurred = true
    public var contradicts = false
    public let delivery: PendingDelivery
    private var editingExtraction: UUID?
    private let service: any BehaviorPatternServicing

    public init(service: any BehaviorPatternServicing, delivery: PendingDelivery) {
        self.service = service
        self.delivery = delivery
    }

    public var canSubmit: Bool {
        guard !loading, !delivery.saving, !delivery.backupPaused, delivery.pending == nil,
            let draft = try? draft(), (try? draft.validate()) != nil
        else { return false }
        return true
    }
    public var fixedEpisodeDate: Bool {
        guard let episodeId else { return false }
        return selected?.evidence.contains { $0.episodeId == episodeId && $0.extractionId != editingExtraction } == true
    }
    public var episodes: [BehaviorEvidenceRecord] {
        var seen = Set<UUID>()
        return selected?.evidence.filter { seen.insert($0.episodeId).inserted } ?? []
    }

    public func refresh() async {
        guard !loading, !delivery.backupPaused else { return }
        loading = true
        self.error = nil
        selected = nil
        defer { loading = false }
        do {
            patterns = try await service.behaviorPatterns()
            if let selectedId { selected = try await service.behaviorPattern(id: selectedId) }
        } catch {
            patterns = []
            self.error = "Не удалось обновить наблюдения. Проверьте подключение к профилю."
        }
    }

    public func select(_ id: UUID?) async {
        guard !loading, !delivery.backupPaused, !delivery.saving, delivery.pending == nil else { return }
        selectedId = id
        selected = nil
        editingExtraction = nil
        episodeId = nil
        guard let id else { return }
        loading = true
        self.error = nil
        defer { loading = false }
        do {
            let record = try await service.behaviorPattern(id: id)
            guard record.id == id else { throw ClientFailure.invalidResponse }
            selected = record
            if let source = editorSource, let existing = record.evidence.first(where: { $0.messageId == source.id }) {
                try apply(existing, source: source)
            }
        } catch {
            selected = nil
            self.error = "Не удалось загрузить основания наблюдения."
        }
    }

    public func begin(_ source: JournalMessage) async {
        guard !loading, !delivery.saving, !delivery.backupPaused, delivery.pending == nil else { return }
        loading = true
        editorSource = nil
        self.error = nil
        defer { loading = false }
        do {
            let current = try await service.behaviorSource(id: source.id)
            guard current.id == source.id, current.role == "owner" else { throw ClientFailure.invalidResponse }
            patterns = try await service.behaviorPatterns()
            selectedId = nil
            selected = nil
            editingExtraction = nil
            editorSource = current
            title = ""
            eventDescription = ""
            quote = String(current.text.prefix(240))
            occurrenceDate = Date()
            episodeId = nil
            occurred = true
            contradicts = false
        } catch { self.error = "Не удалось открыть актуальную запись для подтверждения основания." }
    }

    public func beginEditing(_ evidence: BehaviorEvidenceRecord, in pattern: BehaviorPatternRecord) async {
        guard !loading, !delivery.saving, !delivery.backupPaused, delivery.pending == nil else { return }
        loading = true
        editorSource = nil
        self.error = nil
        defer { loading = false }
        do {
            let current = try await service.behaviorSource(id: evidence.messageId)
            let fresh = try await service.behaviorPattern(id: pattern.id)
            guard fresh.id == pattern.id, current.id == evidence.messageId, current.role == "owner",
                let existing = fresh.evidence.first(where: { $0.id == evidence.id })
            else { throw ClientFailure.invalidResponse }
            selectedId = fresh.id
            selected = fresh
            editorSource = current
            try apply(existing, source: current)
        } catch { self.error = "Не удалось открыть актуальное основание. Обновите наблюдение." }
    }

    private func apply(_ evidence: BehaviorEvidenceRecord, source: JournalMessage) throws {
        guard let date = BehaviorCalendar.date(evidence.occurredOn) else { throw ClientFailure.invalidResponse }
        editingExtraction = evidence.extractionId
        eventDescription = evidence.description
        quote =
            source.text.range(of: evidence.quote, options: .literal) == nil
            ? String(source.text.prefix(240)) : evidence.quote
        occurrenceDate = date
        episodeId = evidence.episodeId
        occurred = evidence.occurred
        contradicts = evidence.relation == "contradicts"
    }

    public func chooseEpisode(_ id: UUID?) {
        episodeId = id
        if let id, let record = episodes.first(where: { $0.episodeId == id }),
            let date = BehaviorCalendar.date(record.occurredOn)
        {
            occurrenceDate = date
        }
    }

    public func showSource(_ evidence: BehaviorEvidenceRecord) async {
        guard !loading, !delivery.backupPaused else { return }
        loading = true
        defer { loading = false }
        do {
            let source = try await service.behaviorSource(id: evidence.messageId)
            guard source.id == evidence.messageId else { throw ClientFailure.invalidResponse }
            sourceToShow = source
        } catch { self.error = "Не удалось загрузить источник основания." }
    }

    public func closeEditor() { editorSource = nil }

    private func draft() throws -> BehaviorEvidenceDraft {
        guard let source = editorSource, selectedId == nil || selected?.id == selectedId else {
            throw ClientFailure.invalidAssessment
        }
        return BehaviorEvidenceDraft(
            patternId: selectedId, expectedPatternRevision: selected?.revision,
            title: selectedId == nil ? title : nil, messageId: source.id, expectedMessageRevision: source.revision,
            extractionId: editingExtraction, description: eventDescription, quote: quote,
            occurredOn: BehaviorCalendar.day(occurrenceDate), episodeId: episodeId, occurred: occurred,
            contradicts: contradicts)
    }

    public func submit() async {
        guard canSubmit else { return }
        self.error = nil
        do {
            let command = try DesktopCommand.behaviorEvidence(draft())
            if await delivery.save(command) {
                editorSource = nil
                await refresh()
            } else {
                self.error =
                    delivery.pending == nil
                    ? "Подтверждение отклонено. Обновите запись и основания."
                    : "Подтверждение сохранено для повторной отправки."
            }
        } catch { self.error = "Проверьте название, описание события, цитату и дату." }
    }

    public func retry() async {
        guard delivery.pending?.isBehaviorEvidence == true, !delivery.backupPaused else { return }
        if await delivery.retrySave() {
            editorSource = nil
            await refresh()
        }
    }
}
