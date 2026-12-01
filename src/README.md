# Слои приложения

.NET 10; точный SDK и test runner — в `configs/dotnet/global.json`, версии NuGet — в `configs/dotnet/Directory.Packages.props`, транзитивные зависимости — в `packages.lock.json` каждого проекта. xUnit v3 работает через Microsoft.Testing.Platform, не через VSTest.

```sh
sh tools/dotnet.sh restore --locked-mode
sh tools/dotnet.sh format --no-restore --verify-no-changes
sh tools/dotnet.sh build --no-restore
sh tools/dotnet.sh test --no-build --minimum-expected-tests 1
```

Исходники организованы сначала по слою, затем по предметному модулю:

- `domain/` — Kernel и правила State, Journal, Operations.
- `application/` — сценарии, порты, общие абстракции и публичные контракты модулей.
- `infrastructure/` — SQLite, миграции и реализации выходных портов.
- `presentation/` — HTTP-адаптер с зависимостями только на входные контракты и macOS; внутренние слои клиента ещё разделяются.
- `bootstrap/` — запуск и сборка зависимостей Host.

Solution находится в `configs/dotnet/LifeTracker.slnx`. Тесты .NET разделены на `tests/unit/backend`, `tests/integration/backend`, `tests/architecture/backend`; текущий SwiftPM test target пока остаётся внутри macOS-пакета. Это первый срез [плана рефакторинга](../docs/delivery/refactoring-plan.md), а не завершённое разделение всех компонентов.

Зависимости направлены внутрь: Application → Domain/Contracts/Abstractions; Domain → Kernel. Архитектурные тесты проверяют assembly dependencies и ArchUnitNET bytecode rules. Отдельная заведомо ошибочная fixture доказывает обнаружение запрещённой зависимости. Все тестовые данные синтетические.

Проверки реального адаптера, миграций, UI/E2E и release acceptance добавляются вместе с соответствующими компонентами; этот набор не объявляется полным тестированием будущего продукта.

D-004.1: [граница bootstrap, миграции и проверки](../docs/architecture/storage/bootstrap.md). Create не перезаписывает существующую базу; OpenExisting проверяет точную известную схему. Upgrade и recovery ещё не реализованы.

D-004.4: [durable inbox/jobs/outbox](../docs/architecture/storage/durable-jobs.md). Общий SqliteStore/CoreDbContext — Infrastructure.Shared; State и Operations adapters независимы.

D-005: [запуск локального State API и команды проверки](bootstrap/host/LifeTracker.Host/README.md).
