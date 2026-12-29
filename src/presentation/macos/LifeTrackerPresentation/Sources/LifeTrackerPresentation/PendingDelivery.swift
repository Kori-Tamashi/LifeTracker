import Foundation
import LifeTrackerClient
import Observation

/// Observable UI projection; persistence and replay policy live in the application layer.
@MainActor @Observable
public final class PendingDelivery {
    public private(set) var pending: DesktopCommand?
    public private(set) var saving = false
    public private(set) var backupPaused = false
    public private(set) var error: String?
    public private(set) var savedCount = 0
    public private(set) var lastCompletedId: UUID?
    private let coordinator: DeliveryCoordinator

    public init(service: any DeliveryServicing, journal: any PendingAssessmentJournal) throws {
        coordinator = try DeliveryCoordinator(service: service, journal: journal)
        project()
        coordinator.stateChanged = { [weak self] in self?.project() }
    }

    @discardableResult public func save(_ command: DesktopCommand) async -> Bool {
        await coordinator.save(command)
    }
    @discardableResult public func retrySave() async -> Bool { await coordinator.retrySave() }
    public func stopForMaintenance(_ stop: () async -> Bool) async throws -> Bool {
        try await coordinator.stopForMaintenance(stop)
    }
    public func beginBackupPause() throws { try coordinator.beginBackupPause() }
    public func endBackupPause() throws { try coordinator.endBackupPause() }

    private func project() {
        pending = coordinator.pending
        saving = coordinator.saving
        backupPaused = coordinator.backupPaused
        savedCount = coordinator.savedCount
        lastCompletedId = coordinator.lastCompletedId
        error = coordinator.problem.map { problem in
            switch problem {
            case .persistence: "Не удалось сохранить отправку на диск. Проверьте свободное место; данные не отправлены."
            case .clearFailed: "Не удалось очистить локальную отправку. Повторите после проверки диска."
            case .revisionConflict: "Запись уже изменена. Обновите историю и откройте исправление заново."
            case .rejected: "Сервис отклонил запись. Проверьте данные и повторите исправленную отправку."
            case .responseUnavailable:
                "Ответ не получен. Повторите ту же отправку: запись не будет создана дважды. Отправка сохранена локально и доступна после перезапуска."
            case .leaseUnavailable:
                "Не удалось вернуть доступ к журналу после копирования. Закройте другие клиенты и перезапустите приложение; отправка заблокирована."
            }
        }
    }
}
