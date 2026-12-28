import LifeTrackerClient
import LifeTrackerDomain
import LifeTrackerPresentation
import SwiftUI

public struct JournalView: View {
    @Bindable var workspace: JournalWorkspace
    let connectionAvailable: Bool
    let refreshToken: UUID
    @State private var showObservations = false
    @State private var showEvidenceEditor = false

    public init(workspace: JournalWorkspace, connectionAvailable: Bool, refreshToken: UUID) {
        self.workspace = workspace
        self.connectionAvailable = connectionAvailable
        self.refreshToken = refreshToken
    }

    public var body: some View {
        ScrollViewReader { proxy in
            ScrollView {
                VStack(alignment: .leading, spacing: 20) {
                    HStack {
                        VStack(alignment: .leading, spacing: 6) {
                            Text("Дневник").font(.largeTitle.bold())
                            Text("Ваши записи сохраняются на этом Mac.")
                                .foregroundStyle(.secondary)
                        }
                        Spacer()
                        if workspace.behaviorAvailable && workspace.behavior != nil {
                            Button("Наблюдения", systemImage: "text.book.closed") { showObservations = true }
                                .disabled(workspace.delivery.backupPaused || !connectionAvailable)
                        }
                        Button("Обновить", systemImage: "arrow.clockwise") { Task { await workspace.load() } }
                            .disabled(workspace.loading || workspace.delivery.backupPaused || !connectionAvailable)
                    }
                    if workspace.available == false {
                        Text("Текстовый дневник недоступен в подключённой версии сервиса.").foregroundStyle(.orange)
                    }
                    if workspace.delivery.pending != nil {
                        Text("Есть незавершённая отправка. Новая запись будет доступна после её завершения.")
                            .foregroundStyle(.orange)
                        if workspace.delivery.pending?.isDiary == true {
                            if workspace.delivery.pending?.isDiaryCorrection == true && !workspace.correctionAvailable {
                                Text("Подключённый сервис пока не поддерживает исправления. Отправка сохранена.")
                                    .font(.caption).foregroundStyle(.secondary)
                            }
                            Button("Повторить отправку") { Task { await workspace.retry() } }
                                .disabled(
                                    workspace.delivery.saving || workspace.delivery.backupPaused || !connectionAvailable
                                        || workspace.available != true
                                        || (workspace.delivery.pending?.isDiaryCorrection == true
                                            && !workspace.correctionAvailable)
                                )
                        } else {
                            Text("Завершите отправку оценки на вкладке «Персонаж».").font(.caption).foregroundStyle(
                                .secondary)
                        }
                    }
                    if let error = workspace.delivery.error { Text(error).foregroundStyle(.orange) }
                    if let error = workspace.error { Text(error).foregroundStyle(.orange) }
                    if let editing = workspace.editing {
                        Text("Исправление записи · исходная версия \(editing.revision)").font(.headline)
                        Text(
                            "Предыдущий текст останется в истории. Если запись уже изменена, сервис сообщит о конфликте."
                        )
                        .font(.caption).foregroundStyle(.secondary)
                        Button("Отменить исправление") { workspace.cancelEditing() }
                            .disabled(
                                workspace.delivery.pending != nil || workspace.delivery.saving || workspace.loading
                                    || workspace.delivery.backupPaused)
                    } else {
                        Text("Что произошло? Как вы себя чувствуете?").font(.headline)
                    }
                    if workspace.experimentalAudioAvailable && workspace.editing == nil {
                        HStack {
                            if workspace.audioWorking {
                                ProgressView("Обрабатывается аудио").controlSize(.small)
                            } else if workspace.recording {
                                Button("Остановить запись", systemImage: "stop.circle") {
                                    Task { await workspace.finishRecording() }
                                }
                                Button("Удалить запись", role: .destructive) { workspace.discardRecording() }
                            } else if workspace.canRetryAudio {
                                Button("Проверить расшифровку") { Task { await workspace.processAudio() } }
                                    .disabled(!connectionAvailable || workspace.delivery.backupPaused)
                            } else {
                                Button("Записать голосовую заметку", systemImage: "mic") {
                                    Task { await workspace.startRecording() }
                                }
                                .disabled(
                                    !connectionAvailable || workspace.delivery.backupPaused
                                        || workspace.delivery.pending != nil)
                            }
                        }
                    }
                    TextEditor(text: $workspace.draft)
                        .font(.body).frame(minHeight: 140, maxHeight: 240)
                        .padding(8).background(.quaternary, in: RoundedRectangle(cornerRadius: 12))
                        .disabled(
                            workspace.delivery.pending?.isDiary == true || workspace.delivery.saving
                                || workspace.delivery.backupPaused
                        )
                        .accessibilityLabel("Текст записи дневника")
                        .id("journal-editor")
                    HStack {
                        Text("\(workspace.draft.unicodeScalars.count) / 20 000").font(.caption).foregroundStyle(
                            .secondary)
                        Spacer()
                        if workspace.delivery.saving { ProgressView().controlSize(.small) }
                        Button(
                            workspace.editing == nil ? "Сохранить запись" : "Сохранить исправление",
                            systemImage: "square.and.arrow.down"
                        ) { Task { await workspace.send() } }
                        .buttonStyle(.borderedProminent).disabled(!workspace.canSend || !connectionAvailable)
                    }
                    Divider()
                    Text("Записи").font(.title2.bold())
                    if workspace.loading { ProgressView("Загрузка дневника…") }
                    if workspace.records.isEmpty && !workspace.loading && workspace.available == true {
                        ContentUnavailableView(
                            "Пока нет записей", systemImage: "book.closed",
                            description: Text("Начните с короткой заметки о сегодняшнем дне."))
                    }
                    LazyVStack(alignment: .leading, spacing: 16) {
                        ForEach(workspace.records) { record in
                            VStack(alignment: .leading, spacing: 10) {
                                HStack {
                                    Text(record.recordedAt.formatted(date: .abbreviated, time: .shortened)).font(
                                        .headline)
                                    Spacer()
                                    Text("Ваша запись · версия \(record.revision)").font(.caption).foregroundStyle(
                                        .secondary)
                                }
                                Text(record.text).textSelection(.enabled).frame(
                                    maxWidth: .infinity, alignment: .leading)
                                if let reply = workspace.replyText(for: record) {
                                    Text("Ответ локального ИИ").font(.caption).foregroundStyle(.secondary)
                                    Text(reply).textSelection(.enabled)
                                }
                                if workspace.experimentalReplyAvailable && workspace.replyText(for: record) == nil {
                                    if workspace.replyingTo == record.id {
                                        ProgressView("Готовится ответ").controlSize(.small)
                                    } else {
                                        Button("Ответ локального ИИ") {
                                            Task { await workspace.requestReply(to: record) }
                                        }
                                        .disabled(
                                            workspace.replyingTo != nil || workspace.delivery.backupPaused
                                                || !connectionAvailable)
                                    }
                                }
                                if workspace.correctionAvailable {
                                    Button("Исправить") { Task { await workspace.beginEditing(record) } }
                                        .disabled(!workspace.canStartEditing || !connectionAvailable)
                                }
                                if workspace.behaviorAvailable, let behavior = workspace.behavior {
                                    Button("В наблюдение") {
                                        Task {
                                            await behavior.begin(record)
                                            showEvidenceEditor = behavior.editorSource != nil
                                        }
                                    }.disabled(
                                        behavior.loading || workspace.delivery.pending != nil
                                            || workspace.delivery.backupPaused || !connectionAvailable)
                                }
                                if workspace.historyAvailable {
                                    Button("История версий") { workspace.historyTarget = record }
                                        .disabled(workspace.delivery.backupPaused || !connectionAvailable)
                                }
                            }
                            .padding(20).background(.quaternary.opacity(0.4), in: RoundedRectangle(cornerRadius: 16))
                        }
                    }
                    if workspace.nextCursor != nil {
                        Button("Ещё записи") { Task { await workspace.load(reset: false) } }
                            .disabled(workspace.loading || workspace.delivery.backupPaused || !connectionAvailable)
                    }
                }.padding(32)
            }
            .onChange(of: workspace.editing?.id) { _, id in
                if id != nil { withAnimation { proxy.scrollTo("journal-editor", anchor: .top) } }
            }
        }
        .task { await workspace.load() }
        .sheet(isPresented: $showObservations) {
            if let behavior = workspace.behavior {
                BehaviorPatternsView(workspace: behavior, connectionAvailable: connectionAvailable)
            }
        }
        .sheet(isPresented: $showEvidenceEditor, onDismiss: { workspace.behavior?.closeEditor() }) {
            if let behavior = workspace.behavior {
                BehaviorEvidenceEditor(workspace: behavior, connectionAvailable: connectionAvailable)
            }
        }
        .sheet(item: $workspace.historyTarget, onDismiss: { workspace.history.close() }) { record in
            JournalHistoryView(
                workspace: workspace.history, record: record,
                connectionAvailable: connectionAvailable, backupPaused: workspace.delivery.backupPaused)
        }
        .onChange(of: refreshToken) { _, _ in Task { await workspace.load() } }
        .onChange(of: workspace.delivery.savedCount) { _, _ in Task { await workspace.reconcileDelivery() } }
    }
}
