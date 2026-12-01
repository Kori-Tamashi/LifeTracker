# ADR-010 — снимок ленты и общий desktop outbox

Статус: принято для D-012.4, 30 ноября 2026 года. Это текстовый дневник без вывода ИИ, не закрытие R2.

## Контекст и выбор

Для macOS-ленты нужны ограниченные страницы и восстановление незавершённой отправки. Две независимые очереди/блокировки усложнили бы pause/backup и допустили бы конкурирующие мутации из двух вкладок. SQLite rowid не используется как внешний snapshot ID: он не является стабильной гарантией для таблицы без INTEGER PRIMARY KEY при VACUUM. [SQLite rowid tables](https://www.sqlite.org/rowidtable.html).

Выбраны общий индекс последовательности ревизий и единый desktop outbox. Новая таблица/DDL/миграция и второй authoritative store не добавляются. `state_commits` — историческое SQL-имя таблицы в Shared Infrastructure; её FK указывает на общие revisions, а не observations. State и Journal остаются независимыми модулями; Journal не ссылается на State.Application/Infrastructure.

## Лента источников

- Каждая новая Journal revision и её sequence пишутся одной транзакцией. При старте Host явный `PrepareMessageFeedAsync` добавляет отсутствующие **message** revision refs старого профиля; payload/история/receipt не переписываются. Операция идемпотентна и транзакционна. Схема и список применённых миграций не меняются.
- GET messages выбирает owner messages последней revision на watermark, сортирует по времени первой записи в миллисекундах DESC и ID ASC. Исправление не переносит запись в начало. Новые сообщения/исправления после начала обхода видны при обновлении, а не посреди страниц.
- SQL возвращает не больше limit+1 строк: default 50/max100, UI запрашивает25. Snapshot не держит открытую транзакцию между HTTP-запросами. Подписанный cursor связывает профиль/limit/watermark/позицию, живёт24h, имеет отдельный signing domain; другой профиль/limit/подпись/истечение отвергаются. Snapshot/cursor переживает restart и VACUUM; prepare не создаёт новых sequence для уже индексированных revisions.
- Это лента первичных сообщений, не JournalRecord резюме, RAG или психологические выводы. Assistant messages в неё не входят. Полный профиль и история не загружаются в память приложения ради страницы; работа SQL на больших объёмах ещё требует resource qualification.

## Отправка из macOS

PendingDelivery общий для оценок и дневника: один сохранённый command, один ID/key, одна блокировка и единый барьер backup. Существующий путь desktop-pending-assessment.json и lease сохраняются для совместимости backup; название файла не означает вторую БД или отдельный дневник.

Оценки сохраняют прежний envelope. Новая diary command имеет envelope format2 с вложенным command: новый клиент читает оба варианта, старый не может ошибочно прочитать diary как assessment и очистить её после отказа сервера. Текст/ID/body переживают потерю ответа и restart. Ответ принимается только с совпадающим command ID и completed. Ошибки авторизации/сети/неподдерживаемого маршрута сохраняют pending; явные semantic400/409/413/422 освобождают отправку для исправления, текст формы остаётся. Успешный повтор из любой вкладки не оставляет уже отправленный draft доступным для случайной новой отправки.

Форма проверяет journal.text + journal.feed, иначе показывает недоступность подключённой версии. Полный journal/AI всё ещё выключен. Pause запрещает мутации и загрузку ленты; release/resume lease выполняется существующим coordinated backup путём. При смене/остановке профиля обе workspace освобождаются вместе.

## Проверка и границы

SQLite/HTTP: границы/сортировка, watermark при исправлениях и новых записях, restart/VACUUM, legacy prepare, фильтр профиля/owner, изменение limit/порча/истечение cursor. Swift: Unicode, оба envelopes, pending/retry/restart, общий WIP, auth/invalid receipt, недоступность и pause. Live Swift/Core проверяет сохранение/чтение/replay; остальные lifecycle/backup cases сохраняются.

Форма не объявляет auto-analysis, voice, full retention, person/episode resolution или отчёты готовыми. Полная GUI/OS acceptance и release gates остаются отдельными проверками. Ни личный профиль, ни установленная beta автоматически не обновляются.
