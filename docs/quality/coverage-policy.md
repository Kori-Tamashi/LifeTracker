# 🌿 Покрытие и уровни тестирования

Политика цикла после beta.2: **unit ≥90% строк Domain/Application каждого предметного модуля; integration ≥75% строк Infrastructure каждого модуля**. Общий процент проекта не заменяет порог отдельного модуля. Отчёты разных уровней не объединяются. Отсутствующая сборка или тестовый проект — ошибка, а не нулевой знаменатель. Сборки с одними декларациями и нулём исполняемых строк остаются в отчёте.

## Наборы и зависимости

- `tests/unit/backend` — чистые политики и application-сценарии с пассивными портами. Нет SQLite, HTTP, real process или файлового адаптера. Проверка графа запрещает транзитивно принести инфраструктуру через shared fixture.
- `tests/integration/backend` — настоящий SQLite, HTTP loopback, реальные транзакции, rollback и восстановление. Каждый fixture создаёт собственный временный синтетический профиль и освобождает ресурсы.
- `tests/architecture/backend` — правила ссылок/сборок и отрицательные fixtures. Эти проверки не увеличивают продуктовое покрытие.
- `tests/support/backend` — общие контракты репозитория, builders и object mothers. Тесты не ссылаются на другие тестовые сборки ради данных.
- E2E через отдельный процесс и native macOS-набор развиваются следующим срезом; HTTP integration не выдаётся за полную GUI-приёмку.

Детроитская школа — основной подход: реальные доменные значения и наблюдаемый результат. Лондонская школа применяется к значимым взаимодействиям через порты: не создавать новый источник при replay, не обращаться к адаптеру при невалидной команде, сохранить watermark/expiry при continuation. Проверка количества вызовов дополняет проверку бизнес-результата.

`JournalSamples` — object mother типовых синтетических состояний; `ExtractionCandidateBuilder` явно задаёт изменяемые поля claims. SQLite tests используют lifecycle fixtures. Паттерн выбирается по задаче, а не добавляется в каждый тест формально.

## Команды

Сначала один раз выполнить locked restore, форматирование и build. Runner ниже запускает уже собранные DLL и не вызывает MSBuild/restore:

```sh
sh tools/dotnet.sh restore --locked-mode
sh tools/dotnet.sh format --no-restore --verify-no-changes
sh tools/dotnet.sh build --no-restore
python3 tools/test_backend.py unit --coverage --output var/quality/unit
python3 tools/check_coverage.py unit var/quality/unit
python3 tools/test_backend.py integration --coverage --output var/quality/integration
python3 tools/check_coverage.py integration var/quality/integration
python3 tools/test_backend.py architecture
```

Для повторного запуска выбрать новый каталог результатов; старые отчёты не переиспользуются. Runner требует полный успешный summary, минимум один тест, ноль skipped/failed и неизменные DLL после инструментирования. Каждый проект пишет в собственный каталог, поэтому отчёты не перезаписывают друг друга. `--baseline` у coverage checker разрешает только измерение до усиления тестов; не использовать его для допуска CI/CD.

Коллектор — закреплённый `coverlet.MTP 10.1.1`, [параметры пакета](https://www.nuget.org/packages/coverlet.MTP/10.1.1). Native MTP integration описана в [документации .NET](https://learn.microsoft.com/dotnet/core/testing/microsoft-testing-platform-code-coverage). Исключаются тестовые сборки и тестовый support, а не неудобные участки продукта; отдельно проверяется присутствие всех production assemblies соответствующего слоя. Сгенерированный компилятором код обрабатывается стандартным коллектором. Покрытие ветвей и мутации — отдельные сигналы качества; процент строк не доказывает правильность всех ветвей.

## Измерение backend на текущем срезе

| Модуль | Unit: покрыто/строк | Unit % | Integration: покрыто/строк | Integration % |
| --- | --- | --- | --- | --- |
| Journal | 330/345 | 95,65 | 492/496 | 99,19 |
| State | 227/245 | 92,65 | 241/271 | 88,93 |
| Operations | 16/17 | 94,12 | 350/363 | 96,42 |
| Shared | 6/6 | 100 | 465/493 | 94,32 |

121 unit и 160 integration tests; шесть architecture tests учитываются отдельно. Исходный набор 251 сценарий сохранён, добавлены 36 unit-сценариев. До расширения unit baseline составлял 52,75% Journal, 73,88% State, 70,59% Operations и 66,67% Shared. Эти проценты относятся к backend; Swift измеряется отдельно ниже. E2E и новый удалённый CI остаются отдельными критериями.

## Критические мутации backend

`python3 tools/check_mutations.py` создаёт изолированную копию только Git-visible исходников и необходимых fixtures, сначала проверяет неизменённый baseline, затем по одной применяет мутации из `configs/testing/critical-mutations.json`. Рабочие исходники, пользовательские профили и установленные приложения не изменяются. Ошибка сборки, падение runner, пустой или skipped запуск — invalid, а не killed. Для допуска все рассмотренные мутанты должны компилироваться и обнаруживаться тестами.

Проверено 8/8 killed: min→max для баланса; включение правой границы freshness; отсутствие инверсии тревоги; сдвиг порога «хорошо»; потеря шага 0,5; дополнительная retry-попытка; принятие намерения за совершённое действие; включение границы истечения cursor. Это полный результат фиксированного набора критических выражений, **не** mutation coverage всей кодовой базы. Изменение выражения, которое больше не совпадает с reviewed mutation, блокирует проверку и требует пересмотра набора.


## Swift

Все прежние 57 сценариев сохранены: 12 чистых перенесены в unit, остальные 45 — integration; NativeCoreLocator добавляет ещё один сценарий. Добавлено 13 unit-сценариев (25 unit всего, параметризованные варианты runner считает внутри тестов). Fixtures пассивны: `MemoryPendingJournal` хранит переданную команду, `DeliveryServiceFixture` возвращает заданный результат; `CommandMother` даёт типовой ввод, `EnvelopeBuilder` проверяет испорченные persisted envelopes. Реальные lease/restart/network/process сценарии остаются integration.

| Swift-модуль | Уровень | Покрыто/строк | % |
| --- | --- | --- | --- |
| LifeTrackerDomain | unit | 1/1 | 100 |
| LifeTrackerClient (Application) | unit | 308/310 | 99,35 |
| LifeTrackerInfrastructure | integration | 442/466 | 94,85 |

Нулевые декларации ports/enums явно перечислены с объяснениями в `configs/testing/coverage.json`; исполняемые строки не исключаются. Каждый новый исходный файл должен присутствовать в отчёте либо быть явно рассмотренной декларацией без исполнения. Presentation измеряется коллектором, но не подменяет заданные пороги Domain/Application и Infrastructure.

```sh
python3 tools/test_swift.py unit --output var/quality/swift-unit
python3 tools/check_swift_coverage.py unit var/quality/swift-unit
python3 tools/test_swift.py integration --host src/bootstrap/host/LifeTracker.Host/bin/Debug/net10.0/LifeTracker.Host.dll --output var/quality/swift-integration
python3 tools/check_swift_coverage.py integration var/quality/swift-integration
```

Runner очищает только сгенерированный codecov перед запуском, чтобы SwiftPM не объединял старые profraw, требует nonzero passed summary без skips и сохраняет хеш исходников/отчёта. Gate отвергает другой уровень, изменённый отчёт, устаревший исходный код и отсутствующий файл. Для CI готовые test binaries собираются через `sh tools/test_macos.sh unit --build-only --enable-code-coverage` (и integration отдельно); runner с `--skip-build` повторно не компилирует код.
