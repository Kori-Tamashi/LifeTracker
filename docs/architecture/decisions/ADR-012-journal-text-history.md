# ADR-012: постраничная история исходного текста

Статус: принято для D-012.6, 1 декабря 2026 года. История чтения не включает
новый inference, восстановление старой версии поверх текущей или history интерпретаций.

## Контракт и хранение

GET messages/{id}/history читает только owner-message текущего профиля.
Параметры: limit 1–100 (default 25), необязательный before_revision ≥1.
Ответ содержит message_id, items (revision/text/saved_at), next_before_revision.
Saved_at — время записи конкретной revision из recorded_ms, а не исходное
время жизненного события. Порядок определяется номером revision, не часами.

SQL читает не более limit+1 строк. Первое чтение идёт от новых версий к старым;
продолжение использует строгое revision < next_before_revision. Новые исправления
не попадают в уже начатое продолжение и не меняют прочитанные immutable тексты.
Чтобы увидеть новые версии, пользователь обновляет историю с начала.
Это устойчивость при добавлении revisions, не обещание снимка при будущей физической
retention/deletion: такая политика ещё не включена. Отдельного общего cursor store,
новой таблицы или runtime DDL нет.

Числовая граница не является credential/cursor token и не обещает HMAC-binding.
Message ID явный в URL, профиль назначает Host; каждый запрос заново проверяет
owner scope. Перенос границы в другой собственный message — обычная отдельная
выборка его версий, а не доступ к чужому профилю. Unknown, duplicate и невалидные
query parameters дают 400, отсутствующий/чужой/assistant source — 404.
Это отличается от общего snapshot feed с opaque HMAC cursor в ADR-010.

## Клиент

Окно истории readonly: тексты можно выделять/копировать; скрытой команды отката
нет. Следующая страница не стирает прежние версии при отказе сети. Fence каждого
открытия не даёт запоздалому ответу заменить другой message или вновь заполнить
закрытое окно. In-flight счётчик входит в Journal busy: coordinated backup ждёт
завершения чтений, в backup pause новые запросы не начинаются.

Capability journal.history включает кнопку отдельно от полного journal/ИИ.
Новый клиент запрашивает сводку возможностей Journal одним вызовом capabilities;
старые реализации порта получают history=false через default method.
Доставка mutations/outbox не меняется.

## Evidence и ограничения

250 .NET tests passed/0 skipped. Real-file tests: bounded pages, сохранность
original text и saved_at, новая correction между страницами, restart и owner scope.
HTTP tests: actual history/restart/continuation, query validation/auth/404;
capture содержит 12 responses по 8 OpenAPI schemas.
Swift suite: 57 discovered, live prerequisites skipped там; отдельно 7/7 real
Swift/Core scenarios прошли, включая сохранение → исправление → чтение обеих версий.
Проверены late-result fencing, закрытие/смена message, retry и backup pause.
GUI-приёмка визуального окна и remote CI остаются отдельными gates.

Личные профили не использовались. Это чтение существующих исходников; полный
R2 (локальный диалог/голос, semantic qualification, RAG и retention) не закрыт.
