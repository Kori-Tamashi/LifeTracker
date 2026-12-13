# 🌿 CI и доставка

В engineering-дереве ровно два workflow: `.github/workflows/ci.yml` и `cd.yml`. Реализация цикла после beta.2 описана ниже; фактическое прохождение нового удалённого CI фиксируется отдельно, наличие YAML не считается успешным прогоном.

## CI

| Job | Проверки |
| --- | --- |
| lint | Структура, .NET/Swift зависимости, Ruff, .NET format, actionlint, tooling tests, OpenAPI, BPMN, публикационный allowlist |
| lint-macos | Строгий swift-format |
| build × Linux/macOS | Locked restore, одна общая Debug-сборка backend для тестов; на Mac — Release native продукт, self-contained Core и два coverage harness |
| unit × Linux/macOS | Готовые .NET DLL, ≥90% Domain/Application каждого модуля, architecture; на Mac — Swift unit без I/O и свой coverage gate |
| integration × Linux/macOS | Реальные SQLite/HTTP/transactions, ≥75% Infrastructure каждого модуля и валидация захваченных HTTP responses; Swift live/файлы/процессы на Mac, без skips |
| e2e × Linux/macOS | Внешний процесс: состояние и дневник → исправление → restart → replay; backup/restore, повторная установка .app, сценарии со встроенным native Core |
| critical-mutations | Baseline и восемь reviewed mutants в одноразовых копиях; compiler/runner error — invalid |
| ci-gate | Все перечисленные обязательные jobs должны завершиться success, включая обе платформы |
| release-candidate | После gate запечатывает уже проверенный .app в пользовательский ZIP, добавляет отдельное CI provenance; ничего не компилирует |

Общая сборка и runtime-specific Release-поставка — разные конфигурации. Debug нужен для полного измерения строк без Release-оптимизаций; Swift test harnesses также Debug с coverage. Компиляция происходит только в build job (и отдельно в mutation job по определению эксперимента). Unit/integration/e2e/CD не вызывают build/restore. Production Release Core отдельно проходит E2E из установленного пакета.

`tools/ci_artifacts.py` передаёт бинарники и SwiftPM outputs в tar: source SHA, ОС, архитектура, одинаковый workspace path (SwiftPM metadata) и SHA-256 проверяются при распаковке. NuGet cache привязан к OS и lockfiles; cache экономит скачивание, не заменяет проверку зависимостей. Файлы внутри ZIP и подпись .app проверяются отдельно. Docker не добавлен: текущие интеграции используют настоящие SQLite/loopback-процессы, а macOS/Swift всё равно требуют native runner. Замеры runner durations и размеров артефактов следует использовать для дальнейшей оптимизации, а не обещать выигрыш без измерений.

## CD

Запуск вручную, с номером успешного CI run. Showcase принимает develop; release — соответствующую версии ветку release/* или hotfix/* с неизменившимся head. `showcase` публикует продуктовое дерево main без релиза. `release` дополнительно создаёт редкий значимый релиз. Оба режима используют один и тот же проверенный ZIP: восстановление зависимостей, компиляция и модификация .app в CD запрещены.

Проверяются repository, workflow path, head SHA/ветка/событие, attempt, результаты каждой платформенной job, непрерывность develop, source tree, product digest, SHA-256 ZIP и подпись извлечённого .app. Недоступный/просроченный артефакт означает повторный CI, а не пересборку внутри CD. Для release также нужны актуальная ручная GUI/OS-приёмка, новая версия и краткие notes ≤1200 символов. Существующий тег не заменяется. beta.2 остаётся неизменной.

Релиз получает **один ZIP**: LifeTracker.app и пользовательский README. Provenance, тестовые логи, coverage и инженерные SBOM/evidence остаются артефактами CI; необходимые лицензии находятся внутри приложения. GitHub автоматически предоставляет source archives из продуктового тега. Release notes описывают пользовательские изменения, не внутренний перечень jobs.

После успешного CD очищаются только завершённые ветки с exact-head lease через существующий pruning tool. Отдельного cleanup workflow нет. Автоматические merge/release разрешены владельцем, однако failed/queued/cancelled/skipped checks не дают разрешения на продвижение.

## Main и GitFlow

[ADR-013](../architecture/decisions/ADR-013-product-publication.md) заменяет обычный merge develop → main детерминированной публикацией. Разработка/PR/стабилизация остаются в develop и codex/release/hotfix; исправления продукта начинаются с соответствующего engineering source, а не из обрезанного main. В main два маленьких Actions entrypoints вызывают проверяемые reusable CI/CD **по неизменному SHA** инженерного коммита. Поэтому тесты/инструменты не надо копировать в продуктовую витрину.

Required check новой схемы — `ci-gate`; наличие проверки не доказывает настроенную GitHub branch protection. Серверные правила и текущая доступность прав проверяются отдельно; старый датированный [audit](ci-gate-audit.md) не переписывается задним числом. Платные runners/сервисы не подключаются.

Push, выполненный CD через `GITHUB_TOKEN`, не запускает следующий CI автоматически: это [ограничение событий GitHub](https://docs.github.com/en/actions/concepts/security/github_token), предотвращающее рекурсию. Для независимой квалификации уже опубликованной витрины запускается CI через `workflow_dispatch` на main. Его source job читает engineering SHA из продуктового манифеста, а compare проверяет именно опубликованный коммит. Такой run на main не подходит как источник следующего CD: доставка принимает только квалифицированные engineering-ветки. Дополнительные workflow, токены или платные runners для этого не требуются.


Первый запуск нового workflow выявил порядок установки PyYAML: структурные/API tests должны идти после установки обоих requirements файлов. Этот fail сохранён как evidence квалификации, проверка не отключена.


Платформенные цепочки разделены явно: build-linux → unit-linux/integration-linux/e2e-linux и build-macos → соответствующие macOS jobs. Linux не зависит ни от lint-macos, ни от build-macos; aggregate gate требует обе цепочки. Отрицательные pipeline fixtures проверяют отсутствие транзитивной macOS-зависимости у Linux, полноту aggregate gate, immutable action pins и отсутствие build/restore в test/CD jobs.

### Измеренная длительность

Один полный [квалифицированный запуск](https://github.com/Kori-Tamashi/LifeTracker/actions/runs/46751097564), попытка 1. Ожидание — разница started_at и created_at, выполнение — completed_at минус started_at из GitHub jobs API. Выполнение включает checkout, setup, передачу артефактов и сами команды; это не чистое время тестового метода и не прогноз следующих запусков.

| Job | Ожидание runner, с | Выполнение, с |
| --- | ---: | ---: |
| lint | 2 | 48 |
| lint-macos | 303 | 13 |
| build Linux | 3 | 123 |
| build macOS | 2 | 380 |
| unit Linux / macOS | 3 / 303 | 220 / 87 |
| integration Linux / macOS | 3 / 303 | 59 / 89 |
| E2E Linux / macOS | 2 / 3 | 38 / 67 |
| critical-mutations | 2 | 135 |
| ci-gate / release-candidate | 2 / 2 | 4 / 46 |

Артефакты binaries в этом запуске: 200 704 423 байта Linux и 328 732 691 байт macOS. Разница unit Linux и integration Linux объясняется в том числе передачей артефакта, а не повторной компиляцией. Замер поддерживает передачу готовых outputs и независимые цепочки; Docker не заменяет необходимый нативный macOS toolchain. Очередь runner анализируется отдельно от выполнения и не считается дефектом продукта.


Для сохранения GitFlow релизный source не подменяется текущим develop: release/<version> и hotfix/<version> проверяются отдельно, совпадают с версией кандидата и не могут продвигать устаревший head. После публикации engineering-коммиты возвращаются в develop через merge; отфильтрованный main назад не сливается.

Старый beta bundle/publish CLI выведен из эксплуатации. В beta_release.py остаются metadata/приёмка и read-only проверка исторических evidence; создание/upload релиза выполняет только новый CD. Исторические beta.2 assets не изменяются.

### Закрепление продуктовых entrypoints

Обычный `GITHUB_TOKEN` не предоставляет разрешение `workflows` для изменения файлов `.github/workflows`. Поэтому `configs/delivery/bootstrap.json` закрепляет `workflow_revision` отдельно от версии продуктового исходника. CI витрины читает актуальный `source_revision` из `configs/product.json`, затем вызывает закреплённый reusable workflow. Изменение продуктового кода не меняет байты entrypoints.

Первичная публикация и обновление самой схемы pipeline выполняются подключением с разрешением записи workflow после квалификации CI. Обычный CD заранее сравнивает workflow blobs с текущим main и отклоняет несовпадение до создания дерева/коммита. Отсутствующий bootstrap-файл допустим лишь при подготовке первого закрепляемого коммита; перед эксплуатационной публикацией закрепление обязательно. Проверка прав caller также гарантирует доступ cleanup к чтению PR.

Основания: [область workflow](https://docs.github.com/en/apps/oauth-apps/building-oauth-apps/scopes-for-oauth-apps) и [ограничение GITHUB_TOKEN](https://github.com/orgs/community/discussions/27224).

Квалификация дополнительно сравнивает четыре workflow/entrypoint файла с закреплённым коммитом: изменение pipeline без явного обновления закрепления блокируется. Первый bootstrap подготовлен; успешный remote CI и первоначальная публикация ещё обязательны.

### Возврат продуктового дерева

Для возврата витрины выбирается предыдущий успешный CI на develop с сохранённым release-candidate и запускается CD в режиме `showcase`. Проверки происхождения, хешей и доступности артефакта выполняются заново; `main` получает новый коммит с прежним продуктовым деревом. История не переписывается, теги и опубликованные ZIP не заменяются. Если прежний pipeline отличается от текущих entrypoints, требуется отдельная workflow-authorized операция обновления закрепления. При одновременном изменении main публикация прекращается без force push; повтор выполняется после проверки нового head. Возврат кода не откатывает пользовательскую базу данных: для этого существует отдельное восстановление профиля из локальной копии.
