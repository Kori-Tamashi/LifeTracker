import AppKit
import Foundation
import LifeTrackerClient
import LifeTrackerDomain
import LifeTrackerInfrastructure
import LifeTrackerPresentation
import LifeTrackerUI
import Observation
import ServiceManagement
import SwiftUI

@MainActor @Observable
final class DesktopSession: BackupSession {
    var ownsHost: Bool { runtime.ownsHost }
    var saving: Bool { workspace?.saving == true }
    var stopping: Bool { runtime.phase == .stopping }
    let runtime = NativeRuntime()
    var workspace: AssessmentWorkspace?
    var journal: JournalWorkspace?
    func clearWorkspaces() {
        journal = nil
        workspace = nil
    }

    var maintenanceBusy = false
    var automaticBackupRoot: URL?
    var backupError: String?
    private var activeRoot: URL?
    @ObservationIgnored private var backupSchedule = DailyBackupSchedule()
    @ObservationIgnored private var backupTask: Task<Void, Never>?

    func startBackupPolling() {
        guard backupTask == nil else { return }
        backupTask = Task { [weak self] in
            while !Task.isCancelled {
                await self?.scheduledBackupTick()
                do { try await Task.sleep(for: .seconds(60)) } catch { return }
            }
        }
    }

    func scheduledBackupTick() async {
        let now = Date()
        guard !maintenanceBusy, backupSchedule.isDue(at: now), let catalog = automaticBackupRoot,
            let root = activeRoot, let workspace, !workspace.saving, !workspace.historyLoading,
            journal?.busy != true, !workspace.backupPaused, runtime.phase == .ready, runtime.ownsHost
        else { return }
        maintenanceBusy = true
        defer { maintenanceBusy = false }
        do {
            try workspace.beginBackupPause()
        } catch {
            backupSchedule.failed(at: now)
            self.backupError = "Автокопия отложена: не удалось приостановить журнал."
            return
        }
        var completed = false
        do {
            let command = coreCommand
            try await runtime.withOfflinePause { try await command.run(.daily(source: root, catalog: catalog)) }
            completed = true
        } catch {
            self.backupError =
                "Автокопия не выполнена. Старые снимки сохранены; повторная попытка будет не раньше чем через 15 минут."
        }
        do { try workspace.endBackupPause() } catch {
            completed = false
            self.backupError =
                "Журнал профиля изменился или открыт другим клиентом. Отправка заблокирована; перезапустите LifeTracker после закрытия других клиентов."
        }
        if completed {
            backupError = nil
            backupSchedule.succeeded(at: now)
            refreshToken = UUID()
        } else {
            backupSchedule.failed(at: Date())
        }
    }

    private var preferenceKeys: RuntimePreferencesKeys {
        RuntimePreferencesKeys(
            channel: Bundle.main.infoDictionary?["LifeTrackerReleaseChannel"] as? String,
            version: Bundle.main.infoDictionary?["LifeTrackerReleaseVersion"] as? String)
    }
    private var backupKey: String { preferenceKeys.backup }

    init() {
        if let path = UserDefaults.standard.string(forKey: backupKey) {
            automaticBackupRoot = URL(fileURLWithPath: path)
        }
    }

    func configureAutomaticBackup(_ root: URL?) {
        guard !maintenanceBusy else { return }
        automaticBackupRoot = root
        backupSchedule = DailyBackupSchedule()
        backupError = nil
        if let root {
            UserDefaults.standard.set(root.path, forKey: backupKey)
        } else {
            UserDefaults.standard.removeObject(forKey: backupKey)
        }
    }
    var refreshToken = UUID()
    var error: String?
    var loginStatus = SMAppService.mainApp.status
    private var restored = false
    private var rootKey: String { preferenceKeys.root }
    private var portKey: String { preferenceKeys.port }

    func restore() async {
        guard !restored else { return }
        restored = true
        let environment = ProcessInfo.processInfo.environment
        if let root = environment["LIFETRACKER_RUNTIME_ROOT"] ?? UserDefaults.standard.string(forKey: rootKey) {
            let port =
                environment["LIFETRACKER_PORT"].flatMap(Int.init)
                ?? (UserDefaults.standard.object(forKey: portKey) as? Int) ?? 17841
            await start(root: URL(fileURLWithPath: root), port: port)
        }
    }

    func start(root: URL, port: Int) async {
        guard !maintenanceBusy, runtime.phase == .stopped || runtime.phase == .failed else { return }
        error = nil
        clearWorkspaces()
        let command = coreCommand
        if let catalog = automaticBackupRoot,
            FileManager.default.fileExists(atPath: root.appendingPathComponent("lifetracker.sqlite").path)
        {
            maintenanceBusy = true
            let attemptTime = Date()
            do {
                try await command.run(.daily(source: root, catalog: catalog))
                backupSchedule.succeeded(at: attemptTime)
                backupError = nil
            } catch {
                backupSchedule.failed(at: Date())
                self.backupError =
                    "Автокопия при запуске не выполнена. Старые копии сохранены. Проверьте каталог копий, свободное место и остановку других клиентов/Core."
            }
            maintenanceBusy = false
        }
        await runtime.start(
            NativeHostConfiguration(
                executable: command.executable, arguments: command.hostArguments, root: root, port: port))
        guard runtime.phase == .ready, let client = runtime.client else { return }
        do {
            let stateWorkspace = try AssessmentWorkspace(
                service: client, journal: FilePendingAssessmentJournal(runtimeRoot: root))
            let transcriptionStore = FilePendingJournalTranscription(runtimeRoot: root)
            let pendingTranscription = try transcriptionStore.load()
            workspace = stateWorkspace
            journal = JournalWorkspace(
                service: client, delivery: stateWorkspace.delivery,
                transcriptionStore: transcriptionStore, pendingTranscription: pendingTranscription,
                behaviorService: client)
            activeRoot = root
            UserDefaults.standard.set(root.path, forKey: rootKey)
            UserDefaults.standard.set(port, forKey: portKey)
        } catch {
            _ = await runtime.stop()
            self.error =
                "Не удалось открыть профиль. Проверьте доступ к папке данных и закройте другой клиент LifeTracker."
        }
    }

    private var coreCommand: OfflineProfileMaintenance {
        NativeCoreLocator.command(
            resources: Bundle.main.resourceURL ?? Bundle.main.bundleURL,
            environment: ProcessInfo.processInfo.environment,
            home: FileManager.default.homeDirectoryForCurrentUser)
    }

    var canMaintain: Bool {
        !maintenanceBusy && !runtime.ownsHost && workspace == nil && journal == nil
            && (runtime.phase == .stopped || runtime.phase == .failed)
    }

    func stopForMaintenance() async {
        guard !maintenanceBusy, workspace?.saving != true, journal?.busy != true else { return }
        maintenanceBusy = true
        defer { maintenanceBusy = false }
        do {
            let stopped: Bool
            if let workspace {
                stopped = try await workspace.delivery.stopForMaintenance { await runtime.stop() }
            } else {
                stopped = await runtime.stop()
            }
            if stopped { clearWorkspaces() }
        } catch {
            backupError = "Не удалось освободить журнал профиля. Закройте другие клиенты и повторите остановку."
        }
    }

    func maintain(_ operation: ProfileMaintenanceOperation) async -> Bool {
        guard canMaintain else { return false }
        maintenanceBusy = true
        defer { maintenanceBusy = false }
        do {
            try await coreCommand.run(operation)
            return true
        } catch { return false }
    }

    func reconcileAfterWake() async {
        guard !maintenanceBusy else { return }
        guard runtime.phase == .ready || runtime.phase == .degraded else { return }
        let connected = await runtime.reconcile()
        guard runtime.phase == .ready || runtime.phase == .degraded else { return }
        refreshToken = UUID()
        if connected {
            await workspace?.loadHistory()
            await scheduledBackupTick()
        }
    }

    func toggleLogin() async {
        do {
            if SMAppService.mainApp.status == .enabled {
                try await SMAppService.mainApp.unregister()
            } else {
                try SMAppService.mainApp.register()
            }
            error = nil
        } catch {
            self.error = "Не удалось изменить автозапуск. Проверьте разрешение LifeTracker в настройках входа macOS."
        }
        loginStatus = SMAppService.mainApp.status
    }
}

@MainActor
private final class DesktopDelegate: NSObject, NSApplicationDelegate {
    var session: DesktopSession?
    private var quitting = false
    private var wakeObserver: NSObjectProtocol?

    func applicationDidFinishLaunching(_ notification: Notification) {
        wakeObserver = NSWorkspace.shared.notificationCenter.addObserver(
            forName: NSWorkspace.didWakeNotification, object: nil, queue: .main
        ) { [weak self] _ in
            Task { @MainActor in await self?.session?.reconcileAfterWake() }
        }
    }

    func applicationWillTerminate(_ notification: Notification) {
        if let wakeObserver { NSWorkspace.shared.notificationCenter.removeObserver(wakeObserver) }
    }

    func applicationDidBecomeActive(_ notification: Notification) {
        session?.loginStatus = SMAppService.mainApp.status
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { false }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        guard let session else { return .terminateNow }
        guard !session.maintenanceBusy else { return .terminateCancel }
        guard !quitting else { return .terminateLater }
        quitting = true
        Task {
            let stopped = await session.runtime.stop()
            if stopped { session.clearWorkspaces() } else { quitting = false }
            sender.reply(toApplicationShouldTerminate: stopped)
        }
        return .terminateLater
    }
}

@main
struct LifeTrackerApp: App {
    @NSApplicationDelegateAdaptor(DesktopDelegate.self) private var delegate
    @State private var desktop = DesktopSession()
    @State private var showingBackups = false
    @Environment(\.openWindow) private var openWindow

    var body: some Scene {
        Window("LifeTracker", id: "main") {
            Group {
                if let client = desktop.runtime.client, let workspace = desktop.workspace {
                    VStack(spacing: 0) {
                        if desktop.maintenanceBusy {
                            ProgressView("Создание резервной копии…").padding(12)
                        } else if desktop.runtime.phase == .recovering {
                            ProgressView("Восстановление подключения…").padding(12)
                        }
                        if let error = desktop.runtime.errorMessage {
                            HStack {
                                Text(error).foregroundStyle(.orange)
                                Button("Проверить подключение") { Task { await desktop.reconcileAfterWake() } }
                                    .disabled(desktop.runtime.phase == .recovering)
                            }.padding(12)
                        }
                        if let error = desktop.error { Text(error).foregroundStyle(.orange).padding(12) }
                        if let error = desktop.backupError { Text(error).foregroundStyle(.orange).padding(12) }
                        TabView {
                            DashboardView(
                                client: client, workspace: workspace, refreshToken: desktop.refreshToken,
                                connectionAvailable: desktop.runtime.phase == .ready
                            )
                            .tabItem { Label("Персонаж", systemImage: "person.crop.circle") }
                            if let journal = desktop.journal {
                                JournalView(
                                    workspace: journal, connectionAvailable: desktop.runtime.phase == .ready,
                                    refreshToken: desktop.refreshToken
                                )
                                .tabItem { Label("Дневник", systemImage: "book") }
                            }
                        }
                    }
                } else {
                    ConnectionView(desktop: desktop)
                }
            }
            .sheet(isPresented: $showingBackups) {
                BackupMaintenanceView(desktop: desktop)
            }
            .onAppear {
                delegate.session = desktop
                desktop.startBackupPolling()
                Task { await desktop.restore() }
            }
            .onChange(of: desktop.runtime.phase) { _, phase in
                if phase == .failed { desktop.clearWorkspaces() }
            }
        }
        .defaultSize(width: 980, height: 720)
        .commands {
            CommandMenu("Профиль") {
                Button("Резервные копии…") { showingBackups = true }
                    .disabled(desktop.maintenanceBusy)
            }
            CommandGroup(replacing: .appTermination) {
                Button(desktop.runtime.ownsHost ? "Полностью остановить LifeTracker" : "Завершить LifeTracker") {
                    NSApp.terminate(nil)
                }
                .keyboardShortcut("q")
            }
        }
        MenuBarExtra("LifeTracker", systemImage: "person.crop.circle") {
            Text("LifeTracker " + (Bundle.main.infoDictionary?["LifeTrackerReleaseVersion"] as? String ?? "dev"))
            Text(desktop.runtime.phase.title)
            if desktop.runtime.phase == .ready, !desktop.runtime.ownsHost {
                Text("Подключён внешний сервис; он управляется отдельно")
            }
            if desktop.runtime.phase == .degraded {
                Button("Проверить подключение") { Task { await desktop.reconcileAfterWake() } }
            }
            Button("Открыть LifeTracker") {
                openWindow(id: "main")
                NSApp.activate(ignoringOtherApps: true)
            }
            Button("Резервные копии…") {
                openWindow(id: "main")
                NSApp.activate(ignoringOtherApps: true)
                showingBackups = true
            }
            .disabled(desktop.maintenanceBusy)
            Divider()
            Button(desktop.loginStatus == .enabled ? "Отключить запуск при входе" : "Запускать при входе") {
                Task { await desktop.toggleLogin() }
            }
            if desktop.loginStatus == .requiresApproval { Text("Автозапуск ожидает разрешения macOS") }
            if let error = desktop.error { Text(error) }
            if let error = desktop.backupError { Text(error) }
            Divider()
            Button(desktop.runtime.ownsHost ? "Полностью остановить LifeTracker" : "Завершить LifeTracker") {
                NSApp.terminate(nil)
            }
        }
    }
}

private struct ConnectionView: View {
    let desktop: DesktopSession
    @State private var port = "17841"

    var body: some View {
        VStack(spacing: 20) {
            Image(systemName: "person.crop.square").font(.system(size: 64)).foregroundStyle(.teal)
            Text("LifeTracker").font(.largeTitle.bold())
            Text(Bundle.main.infoDictionary?["LifeTrackerReleaseVersion"] as? String ?? "Development build").font(
                .headline)
            Text(
                "Ранняя бета: используйте отдельную папку для тестирования. Автокопии можно включить в меню «Профиль → Резервные копии»."
            )
            .font(.callout).foregroundStyle(.secondary).multilineTextAlignment(.center)
            Text("Выберите папку данных. Приложение запустит локальный сервис или подключится к уже работающему.")
                .multilineTextAlignment(.center).foregroundStyle(.secondary)
            Text("Локальный сервис работает на вашем Mac.").font(.caption).foregroundStyle(.secondary)
            HStack {
                Text("Порт сервиса")
                TextField("17841", text: $port).frame(width: 100)
            }
            Button("Выбрать папку и запустить…") {
                let panel = NSOpenPanel()
                panel.canChooseFiles = false
                panel.canChooseDirectories = true
                panel.canCreateDirectories = true
                panel.allowsMultipleSelection = false
                panel.prompt = "Выбрать папку данных"
                if panel.runModal() == .OK, let root = panel.url {
                    Task { await desktop.start(root: root, port: Int(port) ?? 0) }
                }
            }
            .buttonStyle(.borderedProminent)
            .disabled(
                desktop.maintenanceBusy || desktop.runtime.phase == .starting || desktop.runtime.phase == .stopping)
            if desktop.runtime.phase == .starting { ProgressView("Запуск локального сервиса…") }
            if desktop.maintenanceBusy { ProgressView("Проверка резервной копии…") }
            if let error = desktop.backupError {
                Text(error).foregroundStyle(.orange).multilineTextAlignment(.center)
            }
            if let error = desktop.error ?? desktop.runtime.errorMessage {
                Text(error).foregroundStyle(.orange).multilineTextAlignment(.center)
            }
        }
        .padding(40).frame(minWidth: 760, minHeight: 540)
    }
}

extension RuntimePhase {
    fileprivate var title: String {
        switch self {
        case .stopped: "Сервис остановлен"
        case .starting: "Сервис запускается"
        case .ready: "Сервис работает"
        case .recovering: "Восстановление подключения"
        case .degraded: "Подключение недоступно"
        case .stopping: "Сервис останавливается"
        case .failed: "Сервис недоступен"
        }
    }
}
