# Исторический снимок статусов до архитектурного цикла

Сохранено 2 декабря 2026 года. Формулировки ниже отражают прежние этапы и могут противоречить более поздним результатам. Актуальный источник — [текущее исполнение](../current-status.md); этот архив не задаёт очередь или разрешение на релиз.

## Сохранённый текст

Контрольная дата: 1 декабря 2026 года (Москва). Проверенная база develop: `b3f6424`, PR #31; beta.2 готовится в release-ветке, [PR #32](https://github.com/Kori-Tamashi/LifeTracker/pull/32). [Приёмка кандидата](../../releases/beta.2-acceptance.md) хранит актуальные результаты; поздние исторические записи ниже не переопределяют её. Это оперативный источник статусов и ближайшей очереди. [План](../development-plan.md) определяет правила и WBS, [progress](../progress.md) хранит историю, [baseline](../baseline/implementation-plan.md) — исходный scope. Процент готовности всего продукта и дата R1 не рассчитаны.

## Состояние результатов

«Реализовано» означает наличие кода; «проверено» — конкретное автоматическое evidence; «принято» — выполнение критериев результата; «выпущено» — включение в main/tag. Выпуск B0 не закрывает приёмку полного R1. Pass дочернего технического результата не закрывает весь D-пакет.

| Результат | Реализация / проверка | Приёмка / выпуск | Остаток и следующий шаг |
| --- | --- | --- | --- |
| D-002/003: фундамент State | Domain/Application, архитектурные и контрактные тесты | Реализованный срез включён в B0 | Coverage/mutation evidence не заявлено |
| D-004/005: хранение и API | SQLite/revisions/receipts, реальные HTTP/restart проверки; [история](../progress.md) | State-срез включён в B0 | Host policies jobs и full R1 quality/performance gates открыты |
| D-006: desktop | Персонаж, ввод, история, исправления, упаковка; Swift/live/package CI | B0 выпущен; M2/UI E2E не принят | Закрыть ручные сценарии и UI automation gap |
| D-007.1: owned runtime | Start/stop/menu/autostart implementation и process tests | В B0; реальный login/GUI/crash recovery не принят | Квалифицировать lifecycle, не менять power/login настройки без действия владельца |
| D-007.2.1: wake revalidation | [PR #15](https://github.com/Kori-Tamashi/LifeTracker/pull/15), автоматические wake/race cases | Только develop, не выпущено | Реальный sleep/wake, orphan/jobs/quota reconciliation открыты |
| D-009.1.1: offline backup | [PR #16](https://github.com/Kori-Tamashi/LifeTracker/pull/16), roundtrip/replay/locks/corruption smoke Linux/macOS | Технический CLI-срез проверен; только develop | [Операторская инструкция](../../architecture/storage/offline-backup.md); UI и partial schedule/retention реализованы в следующих срезах; GUI/общий disk/recovery открыты |
| D-008: Telegram/уведомления | Не реализовано | Не принято и не выпущено | После ограниченного цикла стабилизации |
| D-001/010: Screen Time | Документальный spike; gate unqualified | R1 исходного объёма заблокирован этим gate | Владелец предоставляет provisioning prerequisites либо решает scope; собственного трекера нет |
| D-011…024 | D-012 review/store/correction, текстовый API и desktop лента слиты; synthetic local AI probe слит (#28); модальность/owner-action policy слиты (#29); пользовательское исправление слито (#30); история версий слита (#31) | Полный R2 и следующие этапы не приняты/не выпущены | Q-AI-TEXT не пройден; голос, диалог, память/retention, finance/quests открыты |

Последний слитый продуктовый PR #27: 211 .NET tests локально и Product/Project CI success на точном head `70401a3`, включая повторный macOS run после отмены без выполнения шагов. Текстовый GUI сохранён после quit/restart на изолированном synthetic профиле. Это evidence проверенных сценариев, не процент готовности. Полная R1 [приёмка](../../quality/release-acceptance.md), включая performance, coverage/mutation и target Mac measurements, остаётся открытой.

## B0 и обратная связь

Выпущен `v0.1.0-beta.1`, main SHA `791ddecc3b7dc70a98cb7917155801fbccfb8e16`. Установленная beta.1 не содержит wake/backup изменений из develop. Подтверждение владельца: приложение запускается, явных ошибок не замечено. 21 ноября владелец уточнил: сохранение после полного завершения, исправление в истории и повторное открытие окна через menu bar ещё не проверялись. Эти проверки имеют статус **not run**, не pass и не defect.

Полный сценарий: [первые 10 минут](../../releases/v0.1.0-beta.1.md). В публичных отчётах фиксировать только обезличенный результат; не публиковать записи профиля. Реальный sleep/wake develop требует отдельно собранного тестового пакета; успешный запуск beta.1 не закрывает этот gate.

## Ближайший ограниченный цикл

Цель: закрывать хвосты приёмки и защиты данных до расширения Telegram. Это уточнение порядка работ внутри baseline, без уменьшения R1 scope, обещания даты или автоматического релиза beta.2.

| Порядок / ID | Проверяемый результат | Статус / исполнитель следующего действия | Критерий завершения |
| --- | --- | --- | --- |
| 1 — AC-B0 | Ручная проверка трёх существующих путей | Waiting: владелец, когда удобно; не блокирует независимую инженерию | Отдельный результат каждого сценария и defect при отказе |
| 2 — D-007.2.2 | Квалификация аварийного desktop/Core lifecycle | Дочерний D-007.2.2a: local/remote live pass, PR #18; desktop orphan остаётся открытым | Synthetic process regression для выбранного сбоя; сохранность pending/receipt; отдельно записанные непроверенные GUI/OS пути |
| 3 — D-009.1.2 | Доступный пользователю offline путь backup/restore | D-009.1.2a реализован; process adapter local pass; UI acceptance not run | Явная остановка writers, verify, новый профиль, ошибки без потери исходного; отдельная UI-проверка |
| 4 — D-009.1.3 | Автокопии/retention/disk policy | D-009.1.3a/b: startup/7 daily/local quota и owned Core polling реализованы; UI/OS/RPO и общий footprint открыты | Согласованная с baseline политика, low-space/отказ/restore evidence; декомпозиция до кода |
| 5 — AC-NEXT | Кандидат beta.2 для ручной проверки | Подготовка metadata/evidence/artifact; main/tag не публикуются | Зафиксированный scope/evidence/ограничения; release gates, без переноса старого тега |
| 6 — D-008.1 | Минимальный Telegram State путь | Backlog | Pairing/owner, read/write, retry/dedup после DoR |

Частично выполненные D-006/007/009 остаются на учёте; перевод в backlog не означает завершение. Один активный дочерний результат, один набор ожидания обратной связи AC-B0. Внешние gates Apple/branch protection учитываются как риски/действия, а не дополнительные запущенные задачи разработки.

## Контрольные проблемы

| Проблема | Действие / условие закрытия |
| --- | --- |
| Устаревающие статусы в нескольких документах | Текущие статусы обновлять здесь; progress только дополнять, baseline не переписывать |
| Нет истории фактических трудозатрат | [Учёт исполнения](../execution-measurement.md) со следующего инженерного пакета; прошлое unknown |
| Coverage/mutation/target performance пока без полного evidence | Перед R1 выделить проверяемые пакеты качества; не считать число тестов заменой gate |
| Server-enforced checks не подтверждены заново | [PM-01 audit](../ci-gate-audit.md) остаётся датированным снимком; CI pass не равен защите ветки |
| Apple gate может блокировать весь R1 | Повторять spike только при новых prerequisites; изменение scope решает владелец |

Обновлять после принятого результата, появления дефекта, изменения gate или смены версии. Прогноз пересматривать после пяти сопоставимых измеренных пакетов; до этого сроки и общий процент — unknown.

D-007.2.2a: добавлены live SIGKILL Core → failed → restart и replay pending/receipt без дубликата, а также stop attached → внешний host доступен. Локально и в macOS CI 4 live cases passed ([PR #18](https://github.com/Kori-Tamashi/LifeTracker/pull/18)). Это не аварийное завершение desktop и не тест незавершённой SQLite-транзакции. Подробности — [progress](../progress.md).

D-009.1.2a: экран offline maintenance и process adapter добавлены; локально 5 live cases passed, включая roundtrip через Swift runner. Полная UI-приёмка, автокопии/retention/disk, desktop orphan и R1 остаются открытыми. Cleanup workflow из PR #18 успешно удалил завершённые remote ветки; после fetch/prune локально и удалённо остались main/develop (до открытия следующей задачи).

D-009.1.3a: [запусковые суточные копии](../../architecture/storage/managed-daily-backup.md), 139 .NET cases local pass, включая deterministic Moscow schedule, rotation/restore, low-space/corruption и recovery незавершённой ротации. Startup UI/quit/progress не проверены вручную. RPO/RTO, pre-migration и общий disk gate не закрыты. PR #19 прошёл CI и cleanup, локальные/remote ветки убраны; UI acceptance остаётся not run.

D-009.1.3b: одна background задача tick/60s и wake, bounded retry, coordinated journal/Core pause; submit не прерывается, workspace сохраняется. Внешний Core не останавливается. Local real packaged-Core: 6 live cases pass, включая сохранность pending/workspace и restart после failed backup. GUI-form/real sleep/RPO, pre-migration, общий footprint и desktop orphan ещё открыты. PR #20 прошёл CI/cleanup; исходные ветки убраны, beta.1 остаётся установленной версией.

B1: [кандидат beta.2](../../releases/v0.1.0-beta.2.md), техническая передача для ручной проверки. Release workflow расширен backup smoke и обязательными live cases; develop push release metadata выдаёт artifact без публикации. Настройки beta-версий разделены, beta.1 профиль не переключается. Ручные AC-B0/B1 остаются not run; beta.2 ещё не опубликован. PR #21 прошёл CI и branch cleanup.

Ручная проверка beta.2: владелец подтвердил сохранение после завершения/повторного запуска, исправление с revision 2 и закрытие/повторное открытие через menu bar. UI verify копии показал успех. Полный restore roundtrip ещё не отмечен принятым: после запуска показано предупреждение автокопии. Найден дефект B1-FINDER: обычный `.DS_Store` внутри managed каталога приводил к отказу. Исправление проверяется на синтетике; личные значения/снимки в Git не включаются.

## Приоритет бизнеса: 24 ноября

По явному указанию владельца основная инженерная очередь переключена с эксплуатационных доработок на бизнес-логику. Следующий этап по прежнему продуктовому приоритету — дневник. Открытые R1/backup/UI gates остаются в backlog и не выдаются за пройденные; release scope не сокращён. Не блокировать независимую Journal Domain/Application работу ожиданием этих gates.

D-012.1: [Journal review](../../architecture/modules/journal.md) — immutable proposals/decisions, тип/субъект/полярность, цитаты/версии источника, autoconfirm, stale/eligibility и review use case с idempotency/revision port. Локально 162 .NET tests pass (20 новых Journal cases); real repository, извлекатель, речь и UI ещё не подключены. Q-AI-TEXT сохраняется перед actual local inference/RAG. Дальнейшая очередь: real-store conversations/messages/review → qualification локального извлекателя → пользовательский дневник; Insights/питание отдельными срезами.

D-012.1 / PR #24: повторная Product checks attempt 2 на точном head завершилась success; initial macOS job был cancelled. PR слит после проверки latest check-runs. D-012.2a добавляет real SQLite conversations/messages/proposals/review store без schema change по [ADR-008](../../architecture/decisions/ADR-008-journal-envelopes.md). Локально 174 .NET tests passed, включая restart, concurrent receipt, forced rollback и backup/restore с Journal. HTTP/UI/LLM не включены; редактирование источника со stale cascade и retention — следующий бизнес-срез.

D-012.2b: транзакционное исправление owner-message и dependent stale cascade по quoted/input revision, idempotent correction receipt, исторические цитаты и чтение format=1/2. Локально 184 .NET tests passed; formatter verify, build и структурная проверка прошли. Автопересчёт ИИ/HTTP/UI/retention не реализованы. PR #25 расширяется этим связанным сценарием и проходит CI заново; прежняя попытка macOS не была выполнена. Сравнение inference approaches с количественными метриками добавлено как проектное исследование без выдуманных замеров.

## D-012.3: приём текста (локально проверен, ожидает PR/CI)

PR #25 прошёл Product CI на точном head и слит; исходная ветка удалена. Следующий срез включает Journal.Contracts, синхронный owner text intake/read через Host и real SQLite acceptance transaction без DDL. API — 52 маршрута, 7 включены, остальные 45 явно unavailable; journal.text enabled не означает полный дневник/ИИ. Локально 204 .NET tests и 51 tooling tests pass; locked restore, build без warnings/errors, formatter verify, OpenAPI/runtime contract, process restart и backup/restore smoke прошли. Удалённый CI проверяется отдельно. Desktop, голос, реальная модель, HTTP review/correction и retention не объявляются готовыми. Main/tag и установленное приложение не меняются.

## D-012.4: desktop дневник и snapshot feed

PR #27 расширен пользовательским текстовым срезом, чтобы приём не оставался только API. Добавлены GET messages (53 routes/8 enabled), bounded SQL snapshot feed, общий revision sequence без DDL и legacy prepare. macOS имеет вкладки «Персонаж»/«Дневник», форму, ленту, пагинацию, ошибки/empty/unavailable и безопасный retry. Обе вкладки используют один durable PendingDelivery и backup lease; diary envelope format2 не читается старым клиентом как assessment. Голос/AI не включены.

Локально 211 .NET tests (включая два deterministic race regressions), Swift unit suite и 51 tooling tests прошли; отдельно прошли все 7 live Swift/Core cases, formatter/lint, build и проверка 9 ответов по 7 OpenAPI schemas, backup/restore smoke. На отдельной QA-копии с синтетическим профилем через GUI подтверждены вкладки, пустая форма, сохранение многострочного текста/emoji, очистка формы, просмотр после переключения и полного quit/restart. Это не полная R2 GUI/OS acceptance. PR #27 требует нового CI на расширенном head; старый queued macOS не используется как pass. Установленная beta.1, main/tag и реальные профили не изменялись.

CI на предыдущем head выявил review replay race на Linux: commit между lookup receipt и чтением новой revision давал ложный revision conflict. Добавлена повторная проверка receipt только при отказе Domain transition и deterministic real-store regression для идентичного/конфликтующего payload; пересчитываются все проверки нового head, прежняя ошибка не обходится rerun.

## Модальность извлечений — 1 декабря

Исследовательский PR #28 слит после зелёного CI exact head 1f5c71c; это допуск стенда в кодовую базу, не прохождение Q-AI-TEXT. Новый бизнес-срез вводит Candidate.Modality и OwnerActionPolicy: accepted намерение не становится действием, старые неизвестные поля не угадываются. Format3 сохраняет модальность; format1/2 и старые review fingerprints поддерживаются без повышения типа. Локально 231 .NET tests (0 skipped), 61 tooling tests, build/formatter и локальный render 17 UML/C4 diagrams прошли. Remote CI следующего PR проверяется отдельно; HTTP/UI/inference и rewards не включены.

## D-012.5: desktop source correction

PR #29 прошёл exact-head CI и слит. Новый срез подключает PATCH owner-текста и desktop форму исправления к прежней атомарной correction/stale транзакции. Текст при конфликте остаётся в редакторе; expected revision не повышается автоматически. Outbox format3 сохраняет correction target и не читается старым клиентом как создание. Локально 238 .NET tests/0 skipped, 7 real Swift/Core cases, 11 actual HTTP responses по 7 schemas; OpenAPI 54 routes, 9 enabled/45 unavailable. GUI/remote CI проверяются отдельно, HTTP/UI history и review ещё впереди.

## D-012.6: просмотр предыдущих текстов

Следующий срез добавляет bounded GET messages/{id}/history и readonly окно версий. Локально 250 .NET tests/0 skipped, 7 real Swift/Core cases и 12 HTTP responses по 8 schemas. Late-result/close/switch/retry/backup coordination проверены unit-моделью. GUI и remote CI отдельны. Общий journal/ИИ не включены, release scope не сокращён; после этого среза следующая бизнес-очередь — semantic extraction qualification с явной модальностью и новый holdout.
