# Локальный API v1 — State и приём текста

Запускаемый .NET host, только loopback `127.0.0.1`, порт по умолчанию 17841. Это внутренний результат M1, не релиз R1 и не готовое macOS-приложение.

Из корня репозитория:

```sh
sh tools/dotnet.sh restore --locked-mode
LIFETRACKER_RUNTIME_ROOT="$PWD/var/profile" sh tools/dotnet.sh run --no-restore --no-launch-profile
```

Runtime-root должен быть абсолютным и находиться вне отслеживаемых исходников. Для первого запуска используйте новый каталог. Порт можно задать через LIFETRACKER_PORT; значение 0 предназначено для тестов с автоматически выбранным свободным портом. Остановка developer host — Ctrl-C. Устанавливаемый macOS-клиент умеет запускать собственный host и останавливать его через menu bar; присоединённый внешний процесс он не завершает. UI/login acceptance остаётся открытой.

На первом запуске создаются БД, один профиль и машинный bearer credential в `owner.credential` внутри runtime-root. Токен не печатается и не является пользовательским паролем. Клиент получает его локально; не копировать файл в Git, логи, команды общего доступа или issues. На поддерживаемых Unix системах новый файл имеет permissions 0600. При перезапуске профиль и credential сохраняются. Потеря credential или неподдерживаемая schema требуют отдельного recovery, без скрытого пересоздания профиля/миграции.

## Реализованные операции

| Метод и путь от /api/v1 | Результат |
| --- | --- |
| POST /assessments | Частичная запись 1–4 оценок; durable receipt |
| PATCH /assessments/{id} | Новая ревизия с expected_revision и причиной |
| GET /state/current | Четыре показателя, источник/время/fresh, баланс или unknown |
| GET /assessments | Последняя ревизия каждого наблюдения на snapshot, фильтры и cursor pagination |
| POST /messages | Синхронное сохранение owner-текста, 200 completed; без inference/job |
| GET /messages | Ограниченная owner-лента, snapshot cursor 24h, limit 1–100 |
| GET /messages/{id} | Актуальный исходный текст, версия и conversation_id |
| GET /messages/{id}/history | Owner-текст по версиям, saved_at и exclusive before_revision, limit 1–100 |
| PATCH /messages/{id} | Исправление owner-текста с expected_revision; новая revision и stale зависимостей одной транзакцией |
| GET /capabilities | Явно включённые/отключённые/неподтверждённые возможности |

Все маршруты требуют owner bearer. Профиль назначается сервером, его нельзя выбрать в JSON. Mutation требует Idempotency-Key (8–128 символов); необязательный X-Command-ID — UUID клиента. Без него ID создаёт сервер. Ключ ограничен профилем и семантическим маршрутом; receipt повторной команды сохраняет исходный command ID. Batch receipt не содержит произвольный первый resource_id; IDs доступны в истории. HTTP DTO отделены от Domain/ORM.

JSON: snake_case, RFC3339 timestamp с явным offset, UTC в ответах; required/unknown/duplicate properties проверяются. Ошибки содержат safe code/message/correlation_id. 64 КиБ — технический предел State JSON в этом host; media endpoints ещё выключены и не ограничиваются им как реализованный upload. Trace/header/credential/текст записи не записываются в общие логи.

Остальные 45 операций нормативного контракта возвращают 503 CAPABILITY_UNAVAILABLE. Неизвестный путь — 404. Route inventory configs/api/routes.json генерируется из OpenAPI, проверяется CI и встроен в host; публичные YAML docs не нужны при запуске бинарника. SSE, runtime supervisor, jobs API, полный дневник/finance/quests и фоновые циклы пока не включены.

## История и проверки

История показывает effective revision на начало выдачи, а не все ревизии одного ID. Старые версии остаются в БД; отдельный audit/explain endpoint в этом срезе не включён. Limit 50 (1–100), from включительно, to исключительно, сортировка observed_at desc/id asc. Подписанный cursor связывает профиль/фильтры/limit/snapshot, живёт 24 часа и переживает restart при том же credential. Изменение фильтра, порча или истечение требует нового запроса без cursor. Механизм — [ADR-007](../../../../docs/architecture/decisions/ADR-007-history-cursors.md).

```sh
python3 tools/build_api_manifest.py --check
python3 tools/smoke_local_api.py src/bootstrap/host/LifeTracker.Host/bin/Debug/net10.0/LifeTracker.Host.dll
```

HTTP tests используют настоящий Kestrel и синтетический профиль. В CI реально полученные ответы сверяются с OpenAPI через tools/validate_runtime_contract.py; тела/секреты не выводятся. Full install/update/restore, UI и performance qualification этим не подменяются.

## Offline maintenance

Команды `backup`, `backup-daily`, `verify-backup`, `restore` работают до запуска HTTP. Состав копии, остановка всех writers, примеры и ограничения описаны в [инструкции](../../../../docs/architecture/storage/offline-backup.md). В установленной beta.1 эти команды ещё отсутствуют.

Запусковая автоматика и ограничения ротации: [managed daily backup](../../../../docs/architecture/storage/managed-daily-backup.md).

## Текст дневника D-012.3

POST `/api/v1/messages` принимает `{"text":"Синтетическая запись"}` и необязательный conversation_id существующего разговора. Профиль/роль назначает Host; если разговора нет в запросе, он создаётся атомарно вместе с сообщением и квитанцией. Ответ: 200 completed, resource_id сообщения; Location указывает GET `/api/v1/messages/{id}`. Чтение возвращает current text/revision/role/recorded_at/conversation_id. Оригинальный receipt сохраняется при retry; изменение key payload — 409. Это запись без анализа, не ответ ИИ и не скрытая очередь. Максимум 20000 Unicode scalar values и 256 КиБ JSON у POST/PATCH messages; media/voice пока 503.

Capability `journal.text` включён; общий `journal` выключен и `ai.dialogue` unqualified. Desktop D-012.4 показывает текстовую форму и ленту источников; journal.feed включён отдельно. HTTP review/list-conversations, автоматическая extraction, retention/RAG и voice — дальнейшие отдельные сценарии. Новый .NET host не установлен автоматически поверх пользовательского приложения.

PATCH `/api/v1/messages/{id}` принимает `expected_revision` и `text` (до 20000 Unicode scalar values). Неизменённый текст — 422, stale revision — 409 REVISION_CONFLICT, другой payload того же key — 409 IDEMPOTENCY_CONFLICT. Повтор после restart возвращает исходную квитанцию; recorded_at исходного сообщения не меняется. Исправлять можно только owner-message активного профиля; неизвестный/чужой/assistant ID — 404. Автоматический повторный inference не запускается. Capability journal.correct включён отдельно. История читается через GET messages/{id}/history и readonly окно desktop.

История текста: GET `/api/v1/messages/{id}/history?limit=25&before_revision=4` возвращает версии <4 по убыванию с текстом и временем записи каждой версии. next_before_revision=null завершает обход. Обновление с начала показывает новые corrections; продолжение не включает версии, созданные позднее первой страницы. Только owner-message активного профиля; boundary не является authorization token. Новые query parameters/дубликаты отклоняются. Capability journal.history включён отдельно; [ADR-012](../../../../docs/architecture/decisions/ADR-012-journal-text-history.md).
