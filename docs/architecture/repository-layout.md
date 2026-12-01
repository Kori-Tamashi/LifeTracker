# Структура репозитория

Текущая миграция после beta.2 делает Clean Architecture видимой в дереве каталогов. [Полный план и критерии](../delivery/refactoring-plan.md). Названия слоёв дополняют проверки зависимостей, а не заменяют их.

```text
LifeTracker/
  src/
    domain/{shared,state,journal,operations}/
    application/{shared,state,journal,operations}/
    infrastructure/{shared,state,journal,operations}/
    presentation/macos/
    bootstrap/host/
  tests/{unit,integration,architecture}/backend/
  tests/support/backend/
  configs/dotnet/LifeTracker.slnx # solution и общие настройки .NET
  docs/                          # требования, ADR, схемы, инструкции
  tools/                         # инженерные команды
  .github/workflows/             # миграция к двум CI/CD workflow впереди
```

Contracts располагаются в application соответствующего предметного модуля. Миграции и общий SqliteStore — в infrastructure/shared. Domain не зависит от Application или адаптеров; Application использует собственные порты; bootstrap собирает реализации. HTTP composition/transport и Swift-библиотека ещё требуют внутреннего разделения; текущий перенос не объявляет эту работу завершённой. SwiftPM Tests пока внутри macOS-пакета и будут выделены при разделении клиентских слоёв.

В корне из файлов остаются README.md и .gitignore. SDK/test runner — configs/dotnet/global.json; build/package properties — configs/dotnet; профиль Roslyn — configs/.editorconfig. tools/dotnet.sh выбирает cwd для SDK и экспортирует DirectoryBuildPropsPath/DirectoryPackagesPropsPath, поэтому автоматические корневые файлы не нужны. Все команды сборки/тестов/форматирования в CI и документации используют этот wrapper. EditorConfig обнаруживается через относительные ссылки src/.editorconfig и tests/.editorconfig; единственный файл настроек находится в configs. Нативный IDE при ручной работе должен наследовать те же MSBuild paths; обычный dotnet из корня не является поддерживаемым входом сборки.

AGENTS.md не отслеживается и не переносится в другой каталог репозитория. Правила архитектуры, тестирования и публикации остаются обычной документацией. GitHub workflows остаются в обязательном .github/workflows; языковые package manifests — внутри соответствующих пакетов. Baseline — docs/DESIGN.md.

Локальные private/local/var не отслеживаются: интервью, персональная конфигурация, данные, модели и резервные копии не являются исходниками. Runtime-root выбирается при установке, не выводится из cwd. Генерируемые bin/obj/.build/TestResults/node_modules исключены из Git. Наличие папки на локальном диске не делает её публикуемой.

`tools/check_project.py` проверяет допустимые корневые группы Git-visible файлов; перестановки требуют обновления ссылок, csproj/solution, tooling и CI в том же PR. Правила кода — [coding-standard.md](coding-standard.md).
