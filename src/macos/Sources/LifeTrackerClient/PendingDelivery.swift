import Foundation
import Observation

/// One durable desktop outbox shared by assessment and diary mutations.
@MainActor @Observable
public final class PendingDelivery {
    public private(set) var pending: DesktopCommand?
    public private(set) var saving = false
    public private(set) var backupPaused = false
    public private(set) var error: String?
    public private(set) var savedCount = 0
    public private(set) var lastCompletedId: UUID?
    private let service: any DeliveryServicing
    private let journal: any PendingAssessmentJournal

    public init(service: any DeliveryServicing, journal: any PendingAssessmentJournal) throws {
        self.service = service
        self.journal = journal
        pending = try journal.load()
        try pending?.validateDelivery()
    }

    @discardableResult public func save(_ command: DesktopCommand) async -> Bool {
        guard pending == nil, !saving, !backupPaused else { return false }
        do {
            try command.validateDelivery()
            try journal.store(command)
            pending = command
            return await retrySave()
        } catch {
            self.error = "Не удалось сохранить отправку на диск. Проверьте свободное место; данные не отправлены."
            return false
        }
    }

    @discardableResult public func retrySave() async -> Bool {
        guard let command = pending, !saving, !backupPaused else { return false }
        saving = true
        self.error = nil
        defer { saving = false }
        do {
            let receipt = try await service.submit(command)
            guard receipt.commandId == command.id, receipt.status == "completed" else {
                throw LocalAPIError.invalidResponse
            }
            try journal.clear()
            pending = nil
            savedCount += 1
            lastCompletedId = command.id
            return true
        } catch LocalAPIError.rejected(let status, let code) where [400, 409, 413, 422].contains(status) {
            do { try journal.clear() } catch {
                self.error = "Не удалось очистить локальную отправку. Повторите после проверки диска."
                return false
            }
            pending = nil
            self.error =
                code == "REVISION_CONFLICT"
                ? "Запись уже изменена. Обновите историю и откройте исправление заново."
                : "Сервис отклонил запись. Проверьте данные и повторите исправленную отправку."
        } catch {
            self.error =
                "Ответ не получен. Повторите ту же отправку: запись не будет создана дважды. Отправка сохранена локально и доступна после перезапуска."
        }
        return false
    }

    public func beginBackupPause() throws {
        guard !saving, !backupPaused, let lease = journal as? any BackupPausableJournal else {
            throw LocalAPIError.invalidResponse
        }
        try lease.suspendLease()
        backupPaused = true
    }
    public func endBackupPause() throws {
        guard backupPaused, let lease = journal as? any BackupPausableJournal else {
            throw LocalAPIError.invalidResponse
        }
        do {
            try lease.resumeLease()
            backupPaused = false
        } catch {
            self.error =
                "Не удалось вернуть доступ к журналу после копирования. Закройте другие клиенты и перезапустите приложение; отправка заблокирована."
            throw error
        }
    }
}
