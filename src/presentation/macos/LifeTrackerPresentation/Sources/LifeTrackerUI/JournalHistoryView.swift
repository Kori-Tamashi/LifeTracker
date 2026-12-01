import LifeTrackerClient
import LifeTrackerDomain
import LifeTrackerPresentation
import SwiftUI

struct JournalHistoryView: View {
    @Bindable var workspace: JournalHistoryWorkspace
    let record: JournalMessage
    let connectionAvailable: Bool
    let backupPaused: Bool
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack {
                Text("История записи").font(.title2.bold())
                Spacer()
                Button("Обновить") { Task { await workspace.open(record.id) } }
                    .disabled(workspace.loading || !connectionAvailable || backupPaused)
                Button("Закрыть") { dismiss() }
            }
            Text(
                "Предыдущие тексты сохранены. Здесь можно прочитать и скопировать версии, но нельзя заменить ими текущую запись."
            )
            .font(.caption).foregroundStyle(.secondary)
            if let error = workspace.error { Text(error).foregroundStyle(.orange) }
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 20) {
                    ForEach(workspace.versions) { version in
                        VStack(alignment: .leading, spacing: 8) {
                            Text("Версия \(version.revision)").font(.headline)
                            Text(version.savedAt.formatted(date: .abbreviated, time: .standard)).font(.caption)
                                .foregroundStyle(.secondary)
                            Text(version.text).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                        }.padding(16).background(.quaternary, in: RoundedRectangle(cornerRadius: 12))
                    }
                    if workspace.loading { ProgressView("Загрузка истории…") }
                    if workspace.nextBeforeRevision != nil {
                        Button("Более ранние версии") { Task { await workspace.loadMore() } }
                            .disabled(workspace.loading || !connectionAvailable || backupPaused)
                    }
                }
            }
        }.padding(24).frame(minWidth: 620, idealWidth: 760, minHeight: 400, idealHeight: 600)
            .task(id: record.id) { await workspace.open(record.id) }
    }
}
