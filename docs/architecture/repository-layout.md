# Структура репозитория

После рефакторинга beta.2 Clean Architecture видна в дереве каталогов. [Полный план и критерии](../delivery/refactoring-plan.md). Названия слоёв дополняют проверки зависимостей, а не заменяют их. Ниже инженерное дерево develop; продуктовый main содержит только [публикуемый набор](decisions/ADR-013-product-publication.md).

```text
LifeTracker/
  src/
    domain/{shared,state,journal,operations}/
    application/{shared,state,journal,operations}/
    infrastructure/{shared,state,journal,operations}/
    presentation/{api,macos}/
    bootstrap/{host,macos}/
    # В каждом слое также macos/<уникальное имя Swift-пакета>/
  tests/{unit,integration,architecture}/backend/
  tests/{unit,integration}/macos/
  tests/support/backend/
  tests/e2e/api/
  configs/dotnet/LifeTracker.slnx # solution и общие настройки .NET
  docs/                          # требования, ADR, схемы, инструкции
  tools/                         # инженерные команды
  .github/workflows/             # только CI и CD
```

Contracts располагаются в application соответствующего предметного модуля. Миграции и общий SqliteStore — в infrastructure/shared. Domain не зависит от Application или адаптеров; Application использует собственные порты; bootstrap собирает реализации. HTTP transport находится в presentation/api, bootstrap/host только собирает реализации. Swift тоже разделён на пять слоёв и шесть модулей: чистые типы, application-порты и DeliveryCoordinator, системные адаптеры, наблюдаемые модели, SwiftUI и composition root. SwiftPM harness-пакеты в tests/unit/macos и tests/integration/macos не входят в продуктовые пакеты. Имена каталогов Swift-пакетов уникальны: SwiftPM определяет identity по последнему компоненту пути даже при явном name.

В корне из файлов остаются README.md и .gitignore. SDK/test runner — configs/dotnet/global.json; build/package properties — configs/dotnet; профиль Roslyn — configs/.editorconfig. tools/dotnet.sh выбирает cwd для SDK и экспортирует DirectoryBuildPropsPath/DirectoryPackagesPropsPath, поэтому автоматические корневые файлы не нужны. Все команды сборки/тестов/форматирования в CI и документации используют этот wrapper. EditorConfig обнаруживается через относительные ссылки src/.editorconfig и tests/.editorconfig; единственный файл настроек находится в configs. Нативный IDE при ручной работе должен наследовать те же MSBuild paths; обычный dotnet из корня не является поддерживаемым входом сборки.

AGENTS.md не отслеживается и не переносится в другой каталог репозитория. Правила архитектуры, тестирования и публикации остаются обычной документацией. GitHub workflows остаются в обязательном .github/workflows; языковые package manifests — внутри соответствующих пакетов. Baseline — docs/DESIGN.md.

Локальные private/local/var не отслеживаются: интервью, персональная конфигурация, данные, модели и резервные копии не являются исходниками. Runtime-root выбирается при установке, не выводится из cwd. Генерируемые bin/obj/.build/TestResults/node_modules исключены из Git. Наличие папки на локальном диске не делает её публикуемой.

`tools/check_project.py` проверяет допустимые корневые группы Git-visible файлов; перестановки требуют обновления ссылок, csproj/solution, tooling и CI в том же PR. Правила кода — [coding-standard.md](coding-standard.md).


`tools/check_architecture.py` проверяет все .NET projects, включая транзитивные зависимости unit fixtures. `tools/check_swift_architecture.py` проверяет разрешённый локальный package graph, импорты слоёв и отсутствие системного I/O во внутренних слоях/unit-тестах; компилятор независимо проверяет реальные package/target ссылки. Эти статические правила дополняют архитектурные tests и отрицательные fixtures, но не являются доказательством отсутствия любого динамического I/O.
