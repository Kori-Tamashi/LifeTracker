# Прогресс реализации

20 ноября 2026 года. Проектирование baseline1.0 зафиксировано в [PR #1](https://github.com/Kori-Tamashi/LifeTracker/pull/1), проверка Project checks прошла, PR влит в develop. Main остаётся веткой выпуска; R1 не выпущен.

## Первый срез: D-002 / D-003

- Созданы .NET solution, Kernel, Application.Abstractions и State.Domain/Contracts/Application. Версии SDK и NuGet закреплены, restore выполняется в locked mode.
- Реализованы score 0–10/0,5, актуальность 6 часов, приоритет свежей самооценки перед AI, нормализация тревоги, минимум и пороги баланса. Неизвестные данные не заменяются числами; устаревшие доступны для отображения.
- Прикладные сценарии: частичная запись 1–4 показателей, корректировка новой ревизией, текущая сводка. Порт требует атомарного сохранения receipt, дедупликации, истории и optimistic concurrency. Production-адаптера пока нет.
- Создан Swift package: типизированная сводка и клиент локального API. SwiftUI окно и устанавливаемый `.app` ещё не реализованы.
- 34 .NET-теста локально пройдены: domain, application и architecture, включая отрицательную fixture. 25 design/tooling/schema tests пройдены. 5 Swift contract tests локально пройдены. В PR #2 product/project workflows прошли; PR слит в develop.
- CI: product workflow собирает ядро с анализаторами и форматированием, запускает тесты и Swift package на macOS; итоговый gate требует успеха обеих jobs. Результаты конкретного SHA доступны в PR и Actions; эта запись не заменяет журнал прогона.

Это старт реализации, не завершение R1. Общая матрица 43 acceptance cases остаётся планом; runtime/integration/E2E/restore/installation gates не объявляются пройденными.

## Следующие задачи

D-004: реальный SQLite adapter и транзакционные contract tests, миграции, inbox/outbox. Затем D-005: локальный HTTP API и transport contracts; D-006: SwiftUI персонаж, история и быстрый ввод. D-001 квалифицирует источник Screen Time отдельно; отсутствие квалификации блокирует согласованный R1, но не текущую разработку. Ограничения интеграций, AI и ресурсов остаются в [qualification register](../integrations/qualification.md).

## Управление разработкой

Подготовлен рабочий [план](development-plan.md): ближайшие действия — PM-01 (remote CI gates), ограниченный D-001 Screen Time qualification, затем D-004.1…004.3 и вертикаль M1 через D-005. Scope baseline не изменён; календарные обязательства назначаются после калибровки фактического темпа.

## D-004.1 и проверки рисков

- [PM-01 audit](ci-gate-audit.md): публичные ветки не защищены, rulesets пуст; connector не умеет применять эти настройки. Server-enforced gate остаётся открытым действием, CI перед merge обязателен.
- [D-001.1](../integrations/screen-time-spike.md): изучены export/report/macOS APIs. D-001.2 ожидает специального provisioning prerequisite; Q-APPLE-ACTIVITY не пройден. Scope R1 не изменён.
- D-004.1: [bootstrap](../architecture/storage/bootstrap.md) новой файловой SQLite-базы через EF migration с native qualification, WAL/FULL, lease и проверкой целостности. Существующие базы не изменяются. Добавлены 10 storage tests и одно правило architecture; локально пройдены 45 .NET tests. Linux CI подтверждается отдельно на head PR.
- Следующий основной пакет: D-004.2 — реальные profile-scoped repositories, atomic batch/receipt и idempotency; затем D-004.3 — revisions/concurrency. Текущий DbContext migration-only, repository ещё не реализован.

## D-004.2/004.3 и единая структура

Код перенесён в src/core и src/presentation/macos, .NET-тесты — tests/core, общие настройки — configs; baseline entry — docs/DESIGN.md. Сборочные пути и CI обновлены. EditorConfig, полный dotnet format и строгий swift-format закрепляют языковые стандарты; checker проверяет допустимые корневые группы. Исключения auto-discovery описаны в repository-layout.

Реализован SqliteStateRepository: atomic batch/revision/receipt, profile scope, история, optimistic conflicts и открытие известной существующей схемы без upgrade. Контрактные тесты общие для fake и SQLite; отдельные real-file тесты покрывают rollback/retry/reopen/concurrency и snapshot integrity. Локально пройдены 69 .NET tests, 5 Swift tests и 28 tooling/schema tests, locked restore и обе проверки стиля. Удалённые прогоны фиксируются на head PR; приёмка приложения целиком не объявляется выполненной.

Следующий пакет после gates этого PR — D-004.4 durable inbox/outbox и затем D-005 local API. Schema upgrade/backup/restore и lifecycle ещё не реализованы.

## D-004.4: durable storage primitives

Добавлен модуль Operations и общий Infrastructure.Shared: SQLite store/migration boundary больше не принадлежит State. Inbox acceptance, job/receipt/outbox атомарны; поддержаны claim/lease/heartbeat, fence guard, ограниченные retries, отмена, terminal state и повторное открытие. Изменения State также фиксируют outbox в своей транзакции. Подробная граница и незавершённые host-политики — [durable-jobs](../architecture/storage/durable-jobs.md).

Старые базы с pending migration не обновляются автоматически. Scheduler/delivery loop, fairness, input-revision materialization, ручной retry и lifecycle всё ещё требуют host/use-case реализации. Следующий основной пакет — D-005 local API; R1 не выпущен.

Для D-004.4 локально пройден 101 .NET test (включая State regression), сборка без предупреждений. Старые Swift/tooling проверки не заменяют новый удалённый CI; результат на head PR проверяется перед merge.

## D-005: локальный API и внутренняя веха M1

Реализован запускаемый [Host](../../src/bootstrap/host/LifeTracker.Host/README.md): loopback, machine owner credential, пять State/capabilities operations, строгий HTTP DTO и typed errors. Остальные 46 нормативных операций возвращают capability unavailable. Cursor history использует commit watermark/HMAC/24h TTL; новые записи и коррекции не меняют начатую выдачу. Общая migration дополнена технической commit sequence, без скрытого upgrade старых баз.

Локально пройдены 121 .NET test и process smoke с настоящим остановленным/повторно запущенным CLI: record → restart → read/retry → correction. Шесть реально полученных ответов соответствуют пяти OpenAPI schemas. Полный проектный набор и удалённый CI проверяются перед merge. Это M1 backend/demo scope, не R1 release и не UI acceptance.

Следующий пакет — D-006 SwiftUI-персонаж, быстрый ввод и история через этот API. Автозапуск/lifecycle, scheduler, backup/restore и квалификация Apple остаются отдельными gates.

## Минимальный корень репозитория

Удалены корневые props, .editorconfig и AGENTS.md; SDK config перенесён в configs/dotnet. Общие настройки подключаются через tools/dotnet.sh с явными MSBuild paths, Roslyn использует configs/.editorconfig. CI/команды обновлены, checker запрещает возвращение служебных файлов в корень и AGENTS.md в отслеживаемое дерево. Политики проекта остаются в docs.

## D-006.1: главное окно состояния

Добавлен SwiftUI executable LifeTrackerDesktop: нейтральный 2D-силуэт, серверный баланс, карточки показателей и подробности с источником/временем. Обновление ручное, при активации и раз в минуту. При истечении серверного valid_until баланс скрывается до обновления; ошибка не стирает последний snapshot и не выдаёт его за текущий. Креденциал читается локально из runtime-root; настройки запуска — src/presentation/macos/README.md и tools/run_macos.sh.

Локально Swift executable собран, 8 Swift tests пройдены; presentation tests покрывают expiry boundary, failure со старым snapshot и cancellation. Это реализация D-006.1 без объявления визуальной/UI E2E-приёмки. D-006.2 (ввод/история/исправления), D-006.3 (.app/установка) и R1 gates остаются открытыми. Remote CI проверяется на head PR.

## D-006.2: ввод, история и исправления

Добавлены частичная самооценка 1–4 показателей, шаг 0,5, время/комментарий, cursor history и исправление с причиной/expected revision. Payload и command ID сохраняются до отправки в локальный журнал; повтор после неопределённого результата или перезапуска использует прежний idempotency key. Явный revision conflict не перезаписывает новую версию. При ошибке диска отправка не начинается, повреждённый журнал не сбрасывается; отдельная блокировка предотвращает второй desktop writer.

Локально 16 Swift tests прошли, отдельно live Swift/host integration проверила record → retry → history → correction → conflict. Последняя добавлена в macOS CI вместе со сборкой реального host. Tooling/schema: 30 tests; строгий Swift lint пройден. GUI-автоматизация не смогла выбрать незапакованный executable как native app; visual/UI E2E gate остаётся открытым до D-006.3. Установка, lifecycle и релиз R1 не объявляются готовыми.

## D-006.3: локальный desktop bundle

Добавлены Release `.app`, Info.plist в configs/macos, sealed ad-hoc подпись и манифест исходного commit/dirty status. Установщик допускает только известный состав пакета, проверяет подпись, отказывается обновлять запущенный клиент; staged update восстанавливает прежний пакет при ошибке rename и сохраняет backup при ошибке rollback. Профиль не копируется и не изменяется установкой. Окно без environment предлагает выбрать папку профиля/порт уже работающего host.

Локальный пакет собран/проверен; tooling tests дополнены сценариями безопасности установки. CI дополнен реальной сборкой, verify, установкой и повторным обновлением пакета. После ошибки сеанса повторная GUI-проверка получила «Computer Use permissions are not granted»; визуальная приёмка, UI E2E и M2 остаются открытыми. Это не R1 release; notarization, автозапуск, supervisor и подготовка полного установочного решения не объявляются готовыми.

## D-007.1: owned native runtime

В `.app` включён опубликованный Core с SQLite только для текущего Mac; .NET 10 остаётся установленной зависимостью. Манифест v2 фиксирует SHA-256 Core-файлов; verifier/installer поддерживает обновление старого desktop-only v1. Клиент запускает свой дочерний Process либо подключается к готовому совместимому внешнему сервису. Readiness/timeout, stop при отмене запуска, защита от повторного start и наблюдение раннего выхода реализованы. Полная остановка адресует только собственный дочерний Process, с SIGTERM/10s/SIGKILL; HostOptions ограничивает graceful shutdown десятью секундами.

Добавлены menu bar, reopening окна и delegate, оставляющий процесс живым после закрытия окна; Command-Q ожидает остановки собственного host. Профиль/порт запоминаются локально, настройка Login Items использует SMAppService с явным статусом approval/error. Установка не включает её автоматически. Живой UI/закрытие окна/реальный login пока не квалифицированы из-за отсутствия Computer Use permissions; M2/R1 не объявляются принятыми.

Локально 21 Swift unit/process tests и две live-интеграции прошли, включая Core из настоящего `.app`, сохранность записи при stop/restart и idempotent retry. Tooling/schema — 37 tests; package tests дополнены tamper/path checks для Core. CI выполняет live tests после установки/обновления пакета. Sleep/wake, orphan/crash recovery, scheduler/Telegram и полный lifecycle acceptance остаются D-007.2/следующими пакетами.

## Стабилизация B0 — 0.1.0-beta.1

Разработка ограничена первой тестируемой вертикалью, без новых модулей. B0 gates отделены от полного R1: согласованы beta metadata, отдельные preferences профиля, инструкция ручного теста, third-party notices и dependency inventory. Release workflow повторяет проверки на точном main SHA, собирает ZIP/evidence/checksums и публикует GitHub prerelease. Существующий тег не перемещается; GUI/login и full R1 gates не выданы за pass.

Docker на локальном стенде доступен; Q-DOCKER-STORAGE не закрыт, B0 остаётся native. Публикация и конечный SHA проверяются в GitHub Releases/Actions, а не объявляются этой записью заранее.

## D-007.2.1: revalidation после wake (develop, не beta.1)

Добавлены recovering/degraded и проверка доступности по NSWorkspace.didWakeNotification. Она не создаёт новый Process, не меняет владение внешним host и сохраняет workspace/pending mutation. Временная ошибка API оставляет живой процесс на месте и показывает повторную проверку; stop/cancellation защищены тем же generation token. Deadline запуска/остановки переведён на SuspendingClock, чтобы системный сон не расходовал активное время ожидания.

После проверки обновляются сводка/история без смены identity окна/редактора. Исправлена потеря refresh во время текущей загрузки: несколько запросов объединяются в один последующий fetch. Короткий timeout readiness больше не переносится на пользовательские операции; временная health-session закрывается после probe.

Локально 27 Swift unit/process tests и две live-интеграции с Core beta.1 прошли; tooling/schema — 45 tests. Unit cases моделируют wake callbacks, временный failure/retry, повторное событие, stop/cancel race и pending refresh. Реальный сон ОС/GUI/editor preservation требует ручной квалификации. Lease/job/notification reconciliation, orphan recovery и полный D-007.2 остаются открытыми. Установленный beta.1 bundle и main/tag не обновлялись этим срезом.

## D-009.1.1: offline State snapshot (develop)

Добавлены CLI create/verify/restore для существующего State-профиля. SQLite Backup API, блокировки Core/desktop, inventory и SHA-256, проверка schema/integrity/profile и staging rename предотвращают неполную обычную публикацию. Восстановление только в новый каталог сохраняет credential, receipts и pending journal. Неизвестное содержимое отвергается.

Локально 132 .NET tests прошли; отдельные процессы проверили Core lock, Unix flock desktop, roundtrip и replay без дубликата. Process smoke добавлен в Linux/macOS CI; удалённый результат фиксируется в PR. UI, retention/scheduler/disk policy, power-loss qualification и migration-failure recovery остаются открытыми. Установленный beta.1 и main/tag не обновляются.

## PM-02: актуализация исполнения

Добавлен оперативный реестр: реализация/автоматическая проверка/приёмка/выпуск разделены, beta.1 отделена от develop. Владелец 21 ноября подтвердил, что три ручных сценария AC-B0 пока не проверял; они not run. Очередь сосредоточена на lifecycle и защите данных перед Telegram. Baseline scope не изменён; beta.2 не назначена.

Добавлены правила учёта активного времени/ожиданий/rework и условия будущего EVM-пилота. Исторические трудозатраты unknown; BAC/PV/EV/AC и индексы не рассчитаны. Обновлены устаревшая очередь и формулировка remote CI. Код, main/tag и установленный пакет этим изменением не обновляются.

## D-007.2.2a и уборка завершённых веток

Добавлены две реальные Swift/Core интеграции: SIGKILL собственного дочернего Core, наблюдение failed, restart и повтор сохранённой pending-команды после уже committed receipt без дублирования; stop attached runtime оставляет внешний Core доступным. Harness запускает 4 live tests, managed cases сериализованы из-за общего тестового порта. Production runtime не менялся. Desktop crash/orphan, реальный sleep/login/GUI и crash внутри транзакции не объявляются проверенными.

Локально удалены 16 завершённых веток после проверки дерева и включения remote head в develop; исходные локальные SHA сохранены в refs/archive. Добавлен workflow удаления merged веток с проверкой PR, reachability, текущего SHA и lease. Локальные тесты cleanup проверяют отказ при новом head, open/unmerged PR, fork, постоянных/неподдерживаемых ветках и отсутствии reachability. Remote cleanup выполняется после merge, его результат проверяется отдельно. Main/tag и установленная beta.1 не меняются.

## D-009.1.2a: пользовательский offline backup/restore

В macOS добавлен экран резервных копий: остановка подключения с предупреждением о несохранённой форме, create/verify/restore с выбором каталогов и нового имени. Экран использует отдельный процесс Core CLI без shell. Busy блокирует новый запуск, повторную maintenance и обычный выход; восстановление не заменяет и не переключает текущий профиль автоматически. Внешний host останавливается отдельно, offline writer/desktop locks остаются последней проверкой Core.

Локально 5 live Swift/Core cases passed, включая runner roundtrip/путь с пробелами/отказ live writer и existing destination/receipt replay. Это process evidence, не UI acceptance: панели, release journal, busy/quit, предупреждение о форме и внешний вид остаются not run. Автокопии/retention/disk, desktop orphan и полный R1 не закрыты; beta.1/main/tag не обновляются.

Результат предыдущего PR #18: Product/Project CI successful; cleanup workflow successful, remote inventory main/develop. Завершённая локальная ветка удалена после архивирования SHA.

## D-009.1.3a: startup daily snapshots и ротация

Реализован backup-daily: Moscow после 09:00, профильные managed каталоги, одна копия на дату, verify/restore rehearsal до ротации, семь completed снимков. Catalog lease, строгий inventory и повторная проверка перед удалением. Незнакомые/ручные/предмиграционные файлы не удаляются. При low-space/quota/corruption старые копии сохраняются; прерванная после публикации ротация повторяется на той же дате.

Desktop opt-in сохраняет локальный каталог и вызывает CLI до открытия Core/journal; ошибка показана как предупреждение, обычный запуск разрешён. Бюджет managed каталога профиля 2GB и free reserve 256MiB не подменяют общий footprint 10/20GB. Семь новых real-file tests довели .NET suite до 139 pass; CI дополнен .NET policy tests на macOS. Полная RPO/RTO, continuous scheduler, предмиграционные копии и UI acceptance открыты. Beta.1/main/tag не меняются.

## D-009.1.3b: polling/wake и coordinated offline pause

Добавлены московское daily dedup/15min retry и одна desktop polling-задача вне lifetime окна. Tick/wake пропускает busy, внешний host, saving/historyLoading. Workspace блокирует submit и освобождает journal lease через отдельный BackupPausableJournal port; own Core останавливается, выполняется существующий backup CLI, затем Core запускается снова даже после ошибки копии. Client/workspace сохраняются во время нормальной паузы. Reacquire сравнивает pending bytes и fail-closed блокирует запись при коллизии/изменении. Explicit stop выигрывает у отложенного restart.

Локально package build/verify и 6 live Swift/Core cases прошли, включая normal pause/pending receipt replay и restart после existing-destination refusal. Unit cases: Moscow boundary/retry/no catch-up, before-nine success, lease conflict/changed bytes, in-flight mutation barrier, external host refusal и explicit stop race. Полная GUI-form acceptance, реальный OS sleep/RPO/energy, restart-failure draft, desktop orphan и общий footprint не объявляются пройденными. Main/tag и установленная beta.1 не меняются.

## B1: подготовка кандидата beta.2

Release metadata согласованы на beta.2/build2. Preferences папки/порта/автокопий разделены по beta-версии; legacy beta.1 и development keys сохраняются. Release evidence format2 требует шесть конкретных lifecycle/backup live cases и отдельный backup process smoke. Workflow выдаёт candidate artifacts из чистого develop при изменении release metadata, publish остаётся только exact main.

Добавлены инструкция проверки синтетического профиля и явные remaining GUI/OS/RPO/disk/orphan gates. Это подготовка проверяемого кандидата, не main/tag release и не установка поверх beta.1. Автоматическая проверка не подменяет ручной результат. Данные пользователя/копии не публикуются; старые теги/релизные assets сохраняются.

## B1-FINDER: резервные копии после открытия в Finder

В ручном beta.2 тесте найден отказ startup daily backup: Finder создал `.DS_Store` в managed каталоге. Допущен только обычный файл Finder metadata в каталоге/snapshot; он исключается из manifest artifact inventory и restore. Неизвестные файлы и metadata-ссылки/каталоги по-прежнему дают отказ. Три regression cases проверяют daily same-day/next-day, verify/restore и защиту от ссылок/каталогов. `copies/` исключена из Git как дополнительная локальная backup-папка. Пользовательские файлы не изменялись.

Первые три ручных сценария (restart persistence, revision 2, menu reopen) подтверждены владельцем, UI verify — по сообщению интерфейса; полный restore/automatic daily acceptance остаётся открытым до повторного теста исправленного кандидата. Main/tag и установленная beta.1 не меняются.

## D-012.1: бизнес-логика Journal review

Владелец 24 ноября явно перенёс акцент на бизнес-логику. Добавлены Journal.Domain/Application без HTTP/EF/SDK: типизированные proposals с evidence, ручное/автоподтверждение без превращения гипотезы в факт, revision conflicts, stale после правки источника, accepted/current memory eligibility. Review handler использует clock и scenario repository port с fingerprint/receipt, не universal CRUD. Одинаковые person mentions автоматически не объединяются.

20 новых synthetic Domain/Application cases, всего 162 .NET pass локально; Journal включён в architecture reference guards и locked restore. Реальные SQLite review transactions, source ownership/orchestration, AI extraction/voice/RAG и UI этим срезом не объявляются рабочими. Порядок разработки обновлён без сокращения release scope; main/tag и профиль не меняются.

## D-012.2a: Journal persistence

Добавлен SqliteJournalRepository: conversations/messages/proposals, текущие записи памяти и history, review с atomic compare/revision/receipt. Подтверждение заново валидирует реальный owner-message source и цитату; assistant/другой разговор/подменённый текст не допускаются. Rehydrate проверяет lifecycle; неизвестные envelope versions fail closed. История и idempotent receipts переживают restart, backup/restore сохраняет Journal.

Без runtime DDL и schema/migration изменений: versioned envelopes в общей БД по ADR-008. 174 .NET tests passed локально, включая 11 новых real-file и одну hydration regression. Host/API/UI не подключены; source correction/stale cascade, retention, pagination и AI qualification открыты. PR #24 был слит после успешной повторной попытки CI на точном head; предыдущая macOS cancellation не была обойдена.

## D-012.2b: исправление источника без потери оснований

Добавлены версионные сообщения, CorrectJournalMessageHandler и реальная транзакция correction/stale/receipt. Учитываются не только цитаты, но и InputMessageRevision: устаревший output от старого входа нельзя сохранить как новый proposal. Snapshot сообщения сохраняет исходную роль, conversation/source event и время; correction не стирает старые цитаты. Format=2 сохраняет input revision, format=1 читает её как 1 с проверяемым replay.

10 новых real-file случаев: restart/history, retry/conflict, forced receipt rollback, scope/assistant/no-op/cancellation, concurrent identical correction, input-only dependency, quoted dependency/repeated correction, format upgrade, review race, backup/restore. 184 .NET tests прошли локально; build без warnings/errors и formatter verify прошли. Source correction ещё не подключена к HTTP/UI; stale — сигнал для будущего inference pipeline, не утверждение о готовом пересчёте. Optional исследование reasoning approaches сохраняет метрики и рекомендует эксперимент с гибридом; новый runtime не добавлен.

## D-012.3: owner text intake и локальный HTTP путь

PR #25 слит после успешного CI на head 535e74b; закрытая feature-ветка убрана. Journal.Contracts отделяет внешние DTO/порты от Domain. Текстовая запись создаёт conversation при необходимости, message и обе квитанции атомарно. Semantic retry возвращает прежний receipt; чтение показывает текущую correction revision. Источники не выдаются за выводы ИИ.

Host включает POST messages (200 completed, без job) и новый GET messages/{id}; уточнён OpenAPI и маршрутный manifest. Строгая owner-role/profile граница, Unicode scalar limit 20000, отдельный JSON body cap 256 КиБ без изменения State 64 КиБ. 20 новых synthetic real-store/HTTP cases, локально 204 .NET tests pass; locked restore/formatter/build, 51 tooling tests, 8 actual HTTP responses по 6 OpenAPI schemas и process restart/backup smoke прошли. CI проверяется на публикуемом head. Полный journal/AI/media/UI и автоматическая обработка ещё недоступны. Реальные данные не использовались.

## D-012.4: форма дневника, лента и единая отправка

Текстовый срез расширен до macOS: вкладки персонажа/дневника, source-text форма и лента с ограниченной пагинацией. Общий PendingDelivery сохраняет command ID/body, восстанавливает draft и исключает конкуренцию оценки/дневника; backup pause закрывает оба пути. Новая diary command — envelope format2, старые assessment envelopes читаются. Подтверждённый retry из другой вкладки не оставляет отправленный текст доступным для дублирующей новой записи.

GET messages использует shared state_commits как устойчивую sequence всех Journal revisions; legacy message refs материализуются при старте Host транзакционно, без изменения DDL/payload. HMAC cursor фиксирует snapshot/profile/limit/позицию на24h. Проверены новые записи и correction во время пагинации, restart/VACUUM, legacy prepare, owner/profile/filter scope и ошибки cursor. Решение/границы — ADR-010. 209 .NET tests, Swift unit suite, 7 live Swift/Core, 51 tooling tests, formatter/lint/build, 9 actual HTTP responses по 7 schemas и backup/restore smoke прошли локально; GUI/remote CI evidence отдельны, полный R2 не закрыт.

GUI на изолированной QA-копии: многострочная synthetic запись с emoji сохранена, поле очищено, запись осталась после вкладок и полного quit/restart. QA имела отдельный bundle ID/профиль; личные данные не открывались. Package build/verify прошёл. CI Linux выявил старый review receipt/entity read race; обработчик исправлен повторной проверкой durable receipt при отказе перехода, добавлены два deterministic real-store случая. Никакие tests/gates не отключены.

Исправление review receipt/entity gap прошло полный локальный прогон: 211 .NET tests, format/build и 9 captured responses по 7 schemas. Идентичная команда возвращает первую квитанцию, другая семантика остаётся конфликтом.

## D-012: предварительный local extraction probe — 1 декабря

PR #27 слит в develop после зелёных проверок exact head 70401a3; повторный macOS run выполнен успешно, исходная cancellation не обойдена. Main/tag и установленное приложение не менялись.

PR #28 добавляет loopback-only исследовательский стенд и 16 synthetic development cases; SHA-256-verified Qwen3.5-4B Q4_K_M реально запущен на M5 Pro/24 GiB. Первый результат: precision 0.8125, recall 1.0. До сравнения v1/v2 зафиксированы prompt и 24 новых holdout cases. На них v1: TP21/FP10/FN1; v2: TP20/FP4/FN2 (precision 0.8333, recall 0.9091). Все JSON/evidence проверки прошли, но качество ниже проектного порога. Полный Q-AI-TEXT, речь, cold latency и retrieval не закрыты; профиль и capabilities не подключены. Runtime после эксперимента остановлен.

61 tooling tests и structural checks прошли. Полные параметры, hashes, ошибки и ограничения — [измеренный probe](../research/local-extraction-probe.md). Сумма маленьких action cases не считается полным квалификационным корпусом диалогов.

## D-012: модальность и структурный допуск действий

После зелёного CI исследовательского #28 добавлено независимое поле ClaimModality. OwnerActionPolicy возвращает допустимость/причину отказа для candidate текущего accepted/non-stale extraction: Event/Owner/Affirmed/ReportedOccurrence. Intentions, fiction, questions, hypothetical и legacy Unspecified не становятся действиями даже при autoconfirm. Это структурная граница, не доказательство семантики и не включение ИИ/наград.

Envelope format3 требует явную модальность; старые format1/2 читаются с Unspecified, старые edited review fingerprints сохранены. Проверены restart, proposal/review conflict при изменении только модальности, legacy replay/correction, source stale и обязательность поля. 20 новых случаев, полный .NET прогон 231 passed/0 skipped; build zero warnings/errors и formatter verify прошли. 61 tooling tests и render 17 диаграмм прошли. ADR-011 фиксирует последствия и оставшиеся gates.

## D-012.5: исправление текста через HTTP и desktop

PATCH messages/{id} подключает ранее реализованную correction/stale transaction к ICorrectJournalText. Owner scope, expected_revision, Unicode/body cap, typed 404/409, replay after restart и no-op rejection проверены. Контракт — 54 операции, 9 включены, 45 unavailable. Новые реальные PATCH/read ответы вошли в runtime capture: 11 responses / 7 schemas.

Desktop открывает актуальную запись, защищает несохранённый draft, запрещает no-op, сохраняет target/revision/text в outbox format3 и показывает конфликт без force overwrite. Lost-response restart/cross-tab retry не превращает PATCH в POST. 238 .NET tests passed/0 skipped; Swift unit suite (53 discovered, live prerequisites skipped там), отдельно все 7 live Swift/Core passed с реальным исправлением. Build без warnings/errors, OpenAPI/route/runtime validators и Swift format прошли. GUI-приёмка и полная R2 остаются открытыми.

PR #29 слит после зелёного exact-head CI cdf6f4e, включая macOS. Следующий correction PR проверяется отдельно; main/tag/installed app не менялись.

## D-012.6: доступная история исходного текста

GET messages/{id}/history и readonly desktop окно показывают старые тексты, revision и время записи. SQL limit+1, exclusive revision boundary, owner/profile scope и immutable continuation сохраняют историю после corrections/restart. Swift fence защищает смену/закрытие окна от позднего ответа; in-flight чтения входят в backup busy, capability summary читается одним запросом.

250 .NET tests passed/0 skipped, build zero warnings/errors; Swift suite 57 discovered (7 live prerequisites skipped в unit run), отдельно 7/7 live Swift/Core passed с реальным history read. 12 captured HTTP responses соответствуют 8 OpenAPI schemas. 55 маршрутов: 10 enabled/45 unavailable. ADR-012 фиксирует, почему numeric boundary не является authorization token и чем история отличается от HMAC snapshot feed. GUI/remote CI проверяются отдельно, full R2 и semantic AI qualification не закрыты.

PR #30 слит в develop после зелёного exact-head CI 376a53a, включая macOS; merge 513ac54. Отдельный history-срез ожидает собственный remote CI. Main/tag и установленное приложение не менялись.

## Цикл рефакторинга после beta.2

PR #34/#35 ввели видимые слои .NET/Swift, разделение API/composition, независимые уровни тестов и per-module пороги 90%/75%. Два workflow CI/CD передают проверенные binaries между jobs; CD квалифицирован фактическим обновлением main без компиляции. Продуктовый main `d8c91c8` содержит 143 файла и соответствует источнику `e10642a`; полный CI этого состояния прошёл на обеих платформах. Канонические ignore-правила сохранены, README с логотипом и синтетическими скриншотами проверен на GitHub.

115 tooling tests, 121 .NET unit, 160 integration, 6 architecture, 25 Swift unit и 46 integration; реальные HTTP/E2E/backup сценарии и 8/8 критических mutations проходят. Это не full R1/R2, не полный OS acceptance и не mutation coverage всего проекта. Подробные критерии и ссылки на evidence — [итоговая таблица аудита](refactoring-plan.md#итоговая-проверка-критериев). Отчёт интегрируется отдельным инженерным PR. Beta.2 не переиздавалась; её тег и опубликованный архив сохранены.
