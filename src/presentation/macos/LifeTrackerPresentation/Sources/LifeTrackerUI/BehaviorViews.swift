import LifeTrackerClient
import LifeTrackerPresentation
import SwiftUI

public struct BehaviorPatternsView: View {
    @Bindable var workspace: BehaviorWorkspace
    let connectionAvailable: Bool
    @Environment(\.dismiss) private var dismiss
    @State private var editing = false

    public init(workspace: BehaviorWorkspace, connectionAvailable: Bool) {
        self.workspace = workspace
        self.connectionAvailable = connectionAvailable
    }

    public var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                HStack {
                    Text("Наблюдения и основания").font(.title.bold())
                    Spacer()
                    Button("Обновить") { Task { await workspace.refresh() } }.disabled(blocked)
                    Button("Закрыть") { dismiss() }
                }
                Text(
                    "Ваши наблюдения по подтверждённым событиям. Это оценка оснований, а не диагноз или оценка личности."
                )
                .foregroundStyle(.secondary)
                if let error = workspace.error { Text(error).foregroundStyle(.orange) }
                if workspace.delivery.pending?.isBehaviorEvidence == true {
                    Text("Подтверждение основания сохранено и ожидает отправки.").foregroundStyle(.orange)
                    if let draft = workspace.delivery.pending?.behaviorEvidenceDraft {
                        Text("\(draft.occurredOn) · \(draft.description)").font(.caption)
                    }
                    Button("Повторить подтверждение") { Task { await workspace.retry() } }.disabled(blocked)
                }
                if workspace.loading { ProgressView("Загрузка оснований…") }
                if workspace.patterns.isEmpty && !workspace.loading {
                    ContentUnavailableView(
                        "Пока нет наблюдений", systemImage: "text.book.closed",
                        description: Text(
                            "Откройте запись дневника и выберите «В наблюдение» — так вы добавите первое основание."))
                } else {
                    Picker(
                        "Наблюдение",
                        selection: Binding(
                            get: { workspace.selectedId }, set: { id in Task { await workspace.select(id) } })
                    ) {
                        Text("Выберите наблюдение").tag(UUID?.none)
                        ForEach(workspace.patterns) { pattern in Text(pattern.title).tag(Optional(pattern.id)) }
                    }.disabled(blocked || workspace.delivery.pending != nil)
                }
                if let pattern = workspace.selected {
                    Text(pattern.title).font(.title2.bold())
                    Text(status(pattern.assessment.status)).font(.headline)
                    Text(
                        "Независимых эпизодов: \(pattern.assessment.independentEpisodes) · Календарных дней: \(pattern.assessment.calendarDays)"
                    )
                    Text(
                        "Для повторения нужны 3 эпизода в 2 дня. Для высокого уровня достаточности — 5 эпизодов в 3 дня без противоречий. Несколько цитат одного события считаются одним эпизодом."
                    )
                    .font(.caption).foregroundStyle(.secondary)
                    ForEach(pattern.evidence) { evidence in
                        VStack(alignment: .leading, spacing: 8) {
                            HStack {
                                Text(evidence.occurredOn).font(.headline)
                                Spacer()
                                Text(
                                    evidence.relation == "contradicts"
                                        ? "Противоречащий пример" : "Подтверждающий пример"
                                )
                                .font(.caption).foregroundStyle(.secondary)
                            }
                            Text(evidence.description)
                            if !evidence.occurred { Text("Событие не произошло").font(.caption) }
                            Text("«\(evidence.quote)»").textSelection(.enabled)
                            Text(
                                "Источник: версия \(evidence.messageRevision), актуальная версия \(evidence.currentMessageRevision)"
                            )
                            .font(.caption).foregroundStyle(.secondary)
                            if evidence.isStale {
                                Text("Запись исправлена. Основание исключено до повторного подтверждения.")
                                    .foregroundStyle(.orange)
                            } else if let reason = evidence.exclusionReason {
                                Text(exclusion(reason)).foregroundStyle(.orange)
                            }
                            HStack {
                                Button("Открыть запись") { Task { await workspace.showSource(evidence) } }.disabled(
                                    blocked)
                                Button(evidence.isStale ? "Подтвердить актуальную запись" : "Исправить основание") {
                                    Task {
                                        await workspace.beginEditing(evidence, in: pattern)
                                        editing = workspace.editorSource != nil
                                    }
                                }.disabled(blocked || workspace.delivery.pending != nil)
                            }
                        }.padding(16).background(.quaternary, in: RoundedRectangle(cornerRadius: 12))
                    }
                }
            }.padding(24)
        }.frame(minWidth: 680, minHeight: 540)
            .task { await workspace.refresh() }
            .sheet(isPresented: $editing, onDismiss: { workspace.closeEditor() }) {
                BehaviorEvidenceEditor(workspace: workspace, connectionAvailable: connectionAvailable)
            }
            .sheet(item: $workspace.sourceToShow) { source in
                VStack(alignment: .leading, spacing: 16) {
                    Text("Запись дневника · версия \(source.revision)").font(.title2.bold())
                    ScrollView {
                        Text(source.text).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                    }
                    Button("Закрыть") { workspace.sourceToShow = nil }
                }.padding(24).frame(minWidth: 600, minHeight: 360)
            }
    }

    private var blocked: Bool {
        workspace.loading || workspace.delivery.saving || workspace.delivery.backupPaused || !connectionAvailable
    }
    private func status(_ value: String) -> String {
        switch value {
        case "supported": "Оснований достаточно по правилу повторений"
        case "disputed": "Есть противоречащие примеры"
        default: "Пока недостаточно оснований"
        }
    }
    private func exclusion(_ reason: String) -> String {
        switch reason {
        case "future_date": "Дата события позднее сегодняшней; основание пока не учитывается."
        case "conflicting_episode_date": "Даты одного эпизода противоречат друг другу."
        case "contradicted_episode": "В этом эпизоде есть противоречащий пример; он не усиливает наблюдение."
        case "unknown_episode_or_date": "Идентичность или дата эпизода не подтверждены."
        default: "Основание не подходит для расчёта повторений."
        }
    }
}

public struct BehaviorEvidenceEditor: View {
    @Bindable var workspace: BehaviorWorkspace
    let connectionAvailable: Bool
    @Environment(\.dismiss) private var dismiss

    public init(workspace: BehaviorWorkspace, connectionAvailable: Bool) {
        self.workspace = workspace
        self.connectionAvailable = connectionAvailable
    }

    public var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                Text("Подтвердить основание").font(.title.bold())
                Text("Укажите факт о себе и точную цитату из записи. Дату и связь с эпизодом вы подтверждаете явно.")
                    .foregroundStyle(.secondary)
                if let source = workspace.editorSource {
                    DisclosureGroup("Актуальная запись · версия \(source.revision)") {
                        Text(source.text).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                    }
                }
                Group {
                    Picker(
                        "Наблюдение",
                        selection: Binding(
                            get: { workspace.selectedId }, set: { id in Task { await workspace.select(id) } })
                    ) {
                        Text("Новое наблюдение").tag(UUID?.none)
                        ForEach(workspace.patterns) { pattern in Text(pattern.title).tag(Optional(pattern.id)) }
                    }
                    if workspace.selectedId == nil {
                        TextField("Название наблюдения", text: $workspace.title)
                    }
                    TextField("Событие, например: сделал зарядку", text: $workspace.eventDescription)
                        .accessibilityLabel("Описание события")
                    Picker("Событие", selection: $workspace.occurred) {
                        Text("Произошло").tag(true)
                        Text("Не произошло").tag(false)
                    }
                    Text("Точная цитата из записи").font(.headline)
                    TextEditor(text: $workspace.quote).frame(minHeight: 90, maxHeight: 150)
                        .accessibilityLabel("Цитата основания")
                    Text("\(workspace.quote.unicodeScalars.count) / 1000").font(.caption).foregroundStyle(.secondary)
                    DatePicker(
                        "Дата события", selection: $workspace.occurrenceDate, in: ...Date(), displayedComponents: .date
                    )
                    .environment(\.timeZone, BehaviorCalendar.timeZone).disabled(workspace.fixedEpisodeDate)
                    Picker(
                        "Эпизод", selection: Binding(get: { workspace.episodeId }, set: { workspace.chooseEpisode($0) })
                    ) {
                        Text("Отдельное событие").tag(UUID?.none)
                        ForEach(workspace.episodes) { evidence in
                            Text("\(evidence.occurredOn) · \(String(evidence.description.prefix(40)))").tag(
                                Optional(evidence.episodeId))
                        }
                    }
                    Picker("Связь с наблюдением", selection: $workspace.contradicts) {
                        Text("Подтверждает").tag(false)
                        Text("Противоречит").tag(true)
                    }
                }.disabled(
                    workspace.delivery.pending != nil || workspace.delivery.saving || workspace.delivery.backupPaused)
                if let error = workspace.error { Text(error).foregroundStyle(.orange) }
                if let error = workspace.delivery.error { Text(error).foregroundStyle(.orange) }
                if workspace.delivery.pending?.isBehaviorEvidence == true {
                    Button("Повторить подтверждение") { Task { await workspace.retry() } }
                        .disabled(!connectionAvailable || workspace.delivery.saving || workspace.delivery.backupPaused)
                }
                HStack {
                    Button("Закрыть") {
                        workspace.closeEditor()
                        dismiss()
                    }
                    Spacer()
                    if workspace.delivery.saving { ProgressView().controlSize(.small) }
                    Button("Подтвердить основание") { Task { await workspace.submit() } }
                        .buttonStyle(.borderedProminent).disabled(!workspace.canSubmit || !connectionAvailable)
                }
            }.padding(24)
        }.frame(minWidth: 660, minHeight: 640)
            .onChange(of: workspace.editorSource?.id) { _, value in if value == nil { dismiss() } }
    }
}
