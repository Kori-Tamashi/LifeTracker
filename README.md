![LifeTracker](docs/user/assets/lifetracker.svg)

# 🌿 LifeTracker · разработка

Личный дневник и персонаж для macOS. В [beta.2](https://github.com/Kori-Tamashi/LifeTracker/releases/tag/v0.1.0-beta.2) работают самооценки, текстовый дневник, исправления с историей и локальные копии. ИИ-анализ, голос, финансы, квесты и внешние интеграции ещё разрабатываются.

Этот README описывает инженерную ветку. [Пользовательское представление](docs/user/README.md) публикуется в main отдельно от тестов и инструментов. [Текущий цикл рефакторинга](docs/delivery/refactoring-plan.md) не создаёт новый релиз и не меняет beta.2.

## Рабочее место

```text
src/domain/          правила и значения
src/application/     сценарии и порты
src/infrastructure/  SQLite, HTTP-клиент, файлы и процессы macOS
src/presentation/    HTTP API, модели экранов и SwiftUI
src/bootstrap/       сборка зависимостей и запуск

tests/               unit · integration · architecture · e2e
configs/             SDK, зависимости, форматирование, сборка и выпуск
docs/                требования, решения, процессы и инструкции
tools/               проверяемые инженерные команды
```

[Зависимости и структура](docs/architecture/repository-layout.md) · [Стандарт кода](docs/architecture/coding-standard.md) · [Пирамида и покрытия](docs/quality/coverage-policy.md) · [CI/CD](docs/delivery/ci-design.md)

## Запуск разработчиком

Нужны .NET SDK из configs/dotnet/global.json и Apple Swift toolchain для macOS 26.

```sh
sh tools/dotnet.sh restore --locked-mode
sh tools/dotnet.sh build --no-restore
LIFETRACKER_RUNTIME_ROOT="$PWD/var/profile" sh tools/dotnet.sh run
```

В другом терминале: `LIFETRACKER_RUNTIME_ROOT="$PWD/var/profile" sh tools/run_macos.sh`. [Подробности клиента и упаковки](src/presentation/macos/README.md).

## Проверки

```sh
python3 tools/check_project.py
python3 tools/check_architecture.py
python3 tools/check_swift_architecture.py
python3 -m unittest discover -s tests/tools -v
sh tools/dotnet.sh format --no-restore --verify-no-changes
sh tools/format_swift.sh lint
python3 tools/test_backend.py unit --coverage --output var/quality/unit
python3 tools/check_coverage.py unit var/quality/unit
python3 tools/test_backend.py integration --coverage --output var/quality/integration
python3 tools/check_coverage.py integration var/quality/integration
python3 tools/test_backend.py architecture
python3 tools/test_swift.py unit --output var/quality/swift-unit
python3 tools/check_swift_coverage.py unit var/quality/swift-unit
```

Для повторного прогона нужен новый каталог результатов. [Все команды integration/E2E и пороги каждого модуля](docs/quality/coverage-policy.md). Ruff устанавливается из tools/requirements-quality.txt, validators — tools/requirements-design.txt; JavaScript dependencies — `npm ci --prefix tools --ignore-scripts`.

[Проектирование](docs/DESIGN.md) · [Очередь разработки](docs/delivery/development-plan.md) · [Состояние](docs/delivery/current-status.md) · [Правила публикации](docs/delivery/publication-policy.md)

Личные профили, разговоры, токены, модели и копии хранятся в игнорируемых локальных каталогах. В тестах только синтетические данные. В Git нет AGENTS.md и пользовательских credentials.
