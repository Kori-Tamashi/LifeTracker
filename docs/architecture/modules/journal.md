# Journal — извлечения и подтверждение

Бизнес-срезы D-012.1/012.2a/012.2b/012.3/012.4, правила BR-04. Реализованы Domain/Application review и SQLite repository; это ещё не полноценный пользовательский дневник/локальный ИИ; текстовое хранение подключено к локальному API в D-012.3.

## Поведение

- Предложение содержит профиль, разговор, source event, model manifest и типизированные кандидаты: событие, упоминание человека, гипотеза. Субъект (владелец/другой человек) и отрицание/неопределённость сохраняются отдельно.
- EvidenceSpan берёт цитату из предоставленного исходного текста сообщения по проверенному UTF-16 диапазону, хранит ID/revision сообщения и не допускает разрезания surrogate pair. Сам текст summary и классификация кандидата остаются выводом извлекателя: цитата доказывает происхождение, не истинность интерпретации. Смысл отрицания/чужого опыта не угадывается строковыми эвристиками.
- По умолчанию proposal pending и не входит в память. Autoconfirm принимает весь валидный набор, сохраняя гипотезы гипотезами. Невалидный набор целиком отклоняется.
- Confirm/edit/reject возможны только из актуального pending с expected revision. Edit заменяет набор после полной проверки; пустой набор не используется как скрытое удаление. Каждое решение создаёт новую immutable revision, исходная не меняется.
- Принятую гипотезу нельзя стереть повторным reject. Несогласие/пересмотр интерпретаций относится к будущему Insights, не маскируется удалением extraction.
- Новая версия исходного сообщения помечает зависимое извлечение stale, не удаляя историю; более старый повтор/другое сообщение не инвалидирует его. Retrieval допускает только **последнюю** accepted/non-stale revision. Старые принятые версии в истории не являются активным RAG-контекстом.
- Упоминания с одинаковым текстом не объединяются автоматически. Person identity resolution/owner-approved merge и Episode dedup ещё не реализованы.

## Application граница

ReviewExtractionHandler проверяет профиль/команду/decision, снимок edited candidates и semantic fingerprint, возвращает сохранённый receipt при повторе. Repository port должен атомарно проверить expected revision, append историю и сохранить receipt. Scope ключа — профиль + extraction + review operation. Повтор с тем же ключом и иной семантикой — конфликт; повтор с новым command ID, но той же семантикой возвращает первый receipt. Порядок edited candidates не меняет семантику набора. Другой профиль не получает запись.

Infrastructure не вызывается напрямую, ORM/HTTP/AI SDK в Domain/Application отсутствуют. Repository-порты описывают review и конкретные Journal сценарии, а не универсальный CRUD. Общий Clock — Application.Abstractions.

Тесты используют и synthetic double, и настоящий SqliteJournalRepository: restart/receipt/history, конкурентный retry, rollback после revision insert, source ownership/quote checks, память и backup/restore. Архитектурные guards включают Journal Infrastructure. Данные реальных пользователей не используются.

## Следующие бизнес-срезы

1. Retention, HTTP review/correction и полноценные разговоры. Текстовые форма/лента подключены в D-012.4; bounded feed имеет snapshot cursor. Хранение и транзакционное исправление owner-message уже реализованы; извлекатель обязан указывать текущую InputMessageRevision, даже если входное сообщение не процитировано.
2. Подключение локального extraction gateway только после Q-AI-TEXT: schema/semantic corpus (отрицание, чужой опыт, неопределённость), latency/footprint/license. Пока модель unqualified; выдуманный parser или cloud fallback не добавлены.
3. Текстовый/голосовой пользовательский путь и отображение review. Нормативный HTTP DecideExtraction ещё 503; новая возможность не объявляется enabled.
4. Insights: независимые Episode IDs, пороги повторений/дней, противоречия, disagreement и RAG. Eligibility policy этого среза не заменяет retrieval/index или психологический анализ.

Этот пакет не меняет schema, миграции, running app, release tags или существующие профили. Journal.Contracts содержит независимые DTO/порты текстового приёма и чтения; review/correction commands пока внутренние.

## SQLite persistence D-012.2a

SqliteJournalRepository хранит immutable conversations/messages, extraction proposals и review history в общей БД. SourceRole и цитаты сверяются с owner-message, его текущей версией, профилем и разговором. ReadMemory возвращает только current accepted/non-stale извлечения и повторно проверяет текущий источник. Это eligibility query, не FTS/RAG ranking или context-budget реализация.

Физический формат и ограничения: [ADR-008](../decisions/ADR-008-journal-envelopes.md). Runtime migration/новых таблиц нет; используются уже существующие entities/revisions/source_events. Решение/receipt/history атомарны. Неизвестный format и невозможное состояние hydration отвергаются. Proposal replay после review не перезаписывает current revision.

Repository подключён к Host для text intake/read; review/correction endpoints пока недоступны. Снимки сообщений immutable, исправление добавляет новую revision и транзакционно помечает зависимые extraction stale. Retention, pagination, закрытие conversation, person merge и фактический extractor — следующие отдельные сценарии. Перед созданием proposal trusted caller задаёт IDs/роль исходных сообщений; данные из output модели не становятся новым owner-message автоматически.

## Исправление источника D-012.2b

CorrectJournalMessageHandler и scenario port исполняют owner-text correction с profile/message/expected revision и semantic idempotency key. Квитанция содержит новую версию и ID впервые инвалидированных извлечений. ReadMessageHistory возвращает исходные snapshots; старые цитаты разрешаются по прежним revisions. Accepted/pending/rejected зависимости сохраняют acceptance, но становятся stale и не входят в память. Повторное исправление не создаёт лишних revisions уже stale извлечений. Новое предложение по исправленному входу требует явной InputMessageRevision; старый запоздалый output отклоняется. Повтор уже сохранённого первоначального proposal не возвращает его в активную память.

Автоматический повторный inference ещё не поставлен в durable job pipeline: stale marker не выдаётся за пересчитанную интерпретацию. HTTP source correction/review и UI пока не подключены. [Сравнение подходов к выводу и план измерений](../../research/reasoning-approaches.md) отделяет provenance от semantic truth и не объявляет benchmark выполненным.

## Приём текста D-012.3

AcceptJournalTextHandler строит owner-message и при необходимости нейтральный conversation; SqliteJournalRepository принимает их с двумя source receipts одной immediate transaction. Повторный semantic key возвращает исходный receipt до повторного создания сущностей. Конфликт/ошибка последней квитанции откатывает всё. GetJournalMessageQuery фильтрует профиль и возвращает current snapshot без Domain/ORM сериализации. Текст ≤20000 Unicode scalar values, invalid UTF-16 и пустой текст запрещены в Domain, в том числе при correction.

POST `/messages` и GET `/messages/{id}` включены только как сохранение/чтение источника; full journal/AI capabilities не открываются. Нет фонового inference, сетевого вызова модели или выдуманного ответа. Интеграционные тесты покрывают HTTP retry/restart/conversation continuation, отказ медиа/подмены роли, Unicode и JSON limits; real-store cases — rollback после message/source insert, profile isolation и совместимость с extraction/correction. См. [Host API](../../../src/bootstrap/host/LifeTracker.Host/README.md).

## Лента и desktop D-012.4

GET messages — SQL-bounded owner feed с immutable snapshot cursor; общая sequence фиксируется атомарно с Journal revision. Legacy prepare материализует отсутствующие message refs без DDL. Имя state_commits историческое, зависимости на State-модуль нет. [ADR-010](../decisions/ADR-010-journal-feed-and-delivery.md) фиксирует совместимость и ограничения.

macOS вкладка дневника использует общую PendingDelivery с оценками и существующий backup lease. Новая diary command имеет versioned envelope; старые assessment envelopes сохраняются. Текст/command ID/body восстанавливаются после потери ответа/restart. Нет нового файла личных данных, второго outbox или скрытого inference. [Пользовательский путь](../../ux/journal-text.md).

## Модальность и собственные действия

[ADR-011](../decisions/ADR-011-claim-modality.md): Candidate.Modality хранит reported occurrence отдельно от intention/hypothetical/question/fiction; legacy — Unspecified. Автоподтверждение не превращает намерение в действие. OwnerActionPolicy на current extraction возвращает объяснимую структурную допустимость: accepted/non-stale/Event/Owner/Affirmed/ReportedOccurrence. Это не доказательство semantic truth, не правило награды и не запущенный inference.

Extraction writer format=3 требует явную Modality; format1/2 читаются без повышения неизвестного до occurrence. Review fingerprint учитывает новую семантику, сохраняя v1 replay для старых Unspecified edits. Нормализованный proposal replay и source correction сохраняют историю.

## Пользовательское исправление D-012.5

ICorrectJournalText подключает существующую атомарную correction/stale/receipt транзакцию к PATCH messages/{id}. Contract DTO не раскрывает Domain и internal affected-extraction IDs. Типизированные not-found/revision/idempotency ошибки дают 404/409; storage failures не маскируются под конфликт. Desktop берёт актуальный source перед редактированием, сохраняет expected revision и использует тот же durable outbox. Pending PATCH format3 восстанавливается как исправление, а не новая запись. Capability journal.correct отделён от полного journal и AI. Исторические тексты сохранены в repository; HTTP/UI history подключены в D-012.6; review остаётся открытым.

## История источника D-012.6

JournalTextHistoryQuery и отдельный bounded SQLite reader возвращают owner-source revisions по message/profile, revision DESC, limit+1. Контракт не сериализует Domain; saved_at относится к записи версии, а не времени события. Exclusive before_revision продолжает immutable историю без подмешивания новых corrections. History capability, readonly desktop окно, fence запоздалых ответов и координация read-in-flight с backup описаны в [ADR-012](../decisions/ADR-012-journal-text-history.md). Нет нового DDL, outbox или команды восстановления старого текста.

## Экспериментальный голосовой ввод на macOS

Core включает `journal.audio.experimental`, если перед запуском задан абсолютный
`LIFETRACKER_EXPERIMENTAL_JOURNAL_AUDIO_ROOT`. Каталог содержит
`build/bin/whisper-cli`, `build/bin/whisper-vad-speech-segments`,
`ggml-small.bin` и `vad.bin`. Для проверки запускайте тестовый экземпляр
приложения с этой переменной и отдельным синтетическим профилем.

Клиент отправляет PCM WAV (16 кГц, моно, 16 бит) в `POST /api/v1/media`.
Core ставит задачу в SQLite и возвращает идентификатор для запроса
`GET /api/v1/jobs/{id}`. При потере ответа клиент повторно использует
идентификатор команды и исходный WAV. Успешная расшифровка добавляется
в редактируемый черновик. Тишина оставляет черновик без изменений.

Перед включением в пользовательский выпуск нужно проверить запись, тишину,
отмену, редактирование и сохранение расшифровки через собранный macOS-клиент.
Очередь Core хранится на диске. Клиент сохраняет идентификатор принятой
расшифровки в папке профиля и после перезапуска позволяет проверить результат.
Полученный текст остаётся черновиком до сохранения. Core периодически
удаляет исходные WAV, когда на них больше нет ссылок из ожидающих, выполняемых
или повторяемых задач. Результат расшифровки и квитанция остаются в SQLite.
Замер NFR-002 охватывает весь путь от получения минутного аудио до первого
содержательного ответа на целевом Mac.

## D-013.1: достаточность оснований повторяющегося поведения

`BehaviorEvidencePolicy` реализует количественный gate BR-04: минимум три независимых
эпизода в два календарных дня; high — минимум пять эпизодов в три дня.
Неразрешённый противоречащий пример переводит результат в disputed/low.
Уровни low/medium/high обозначают достаточность оснований, не вероятность истинности.

На вход передаются актуальные сохранённые extraction одного профиля для одного
предложенного поведения. Связь supports/contradicts, канонический EpisodeId и дата
самого эпизода по Москве должны быть установлены до расчёта. Дата сохранения
цитаты не заменяет дату события; политика не извлекает смысл из текста.

Считаются только принятые актуальные события владельца с reported occurrence
и определённой полярностью. Отрицательное событие может подтверждать явно выбранное
поведение-пропуск. Планы, гипотезы, чужой опыт, будущие события и неопределённые
утверждения исключаются. Неизвестная дата/идентичность и конфликт дат одного эпизода
не увеличивают счётчик. Повторные цитаты одного эпизода дают один эпизод.
Противоречие без разрешённого EpisodeId или даты всё равно блокирует high.

Результат содержит ссылки на ревизии оснований, противоречащие примеры и причины
исключения. Исправление источника требует повторного расчёта по актуальным snapshots;
смешивание исторических ревизий отклоняется. Это доменная основа будущего сценария
интерпретаций, без HTTP/UI, хранения выводов или допуска production extractor.


## D-013.2 — подтверждённые владельцем основания

`BehaviorPattern` хранит название наблюдения и ограниченный набор привязок к
неизменяемым извлечениям/цитатам. `PutBehaviorEvidenceHandler` принимает явные
подтверждения владельца: актуальная версия записи, буквальная однозначная цитата,
описание события, московская календарная дата, произошло ли событие,
подтверждает ли оно наблюдение, новый или существующий эпизод. Одна запись
даёт не более одного текущего основания конкретному наблюдению. Несколько записей
об одном эпизоде используют общий ID и дату; одинаковый текст сам по себе не
доказывает идентичность. Лимиты: 100 наблюдений на профиль, 200 оснований на наблюдение.

SQLite одной транзакцией сохраняет реальное accepted `ExtractionRevision`, версию
наблюдения и semantic-idempotency receipt. Сначала проверяется квитанция повтора,
затем актуальность источника и даты. Исключение откатывает все три результата.
Исправление источника помечает зависимый факт stale; явное повторное подтверждение
создаёт новую accepted revision с теми же extraction/candidate IDs. Старые версии и
цитаты остаются доступны. `ReadBehaviorPatternsQuery` проверяет происхождение
снимка и применяет BR-04; численные пороги не дублируются в UI.

GET `/behavior-patterns`, GET `/behavior-patterns/{id}` и POST
`/behavior-patterns/evidence` включены отдельной capability `journal.behavior`.
macOS использует общий durable outbox: envelope format 4, сохранение перед отправкой,
тот же command ID и payload при повторе после перезапуска. Legacy formats не
принимаются как команды нового типа. Пользователь видит источник, обе версии записи,
точную цитату, исключения, независимые эпизоды и достаточность оснований.

Это пользовательские наблюдения и подтверждения, а не автоматическая оценка личности,
диагноз или квалифицированная семантическая экстракция. `owner-confirmed-evidence-v1`
явно отделён от результатов моделей. Производственный extractor требует Q-AI-TEXT.

## Актуальность ответа после изменения памяти

Сохранённый ответ связан с owner-message/revision и эпохой памяти профиля.
Эпоха — число неизменяемых extraction revisions, включая legacy revisions: принятие,
исправление, отклонение и устаревание двигают её независимо от настенных часов.
Перед поиском/генерацией фиксируется эпоха; запись ответа повторно проверяет её
в immediate transaction вместе с версиями использованных фактов. Изменившийся
контекст даёт conflict, а не активный устаревший ответ. Это консервативная
инвалидация всего контекста профиля, без вывода о семантическом влиянии изменения.

Лента разрешает только квитанцию текущей эпохи. Старые квитанции без эпохи читаются
лишь при полном отсутствии истории извлечений; неизвестный старый контекст не
выдаётся за актуальный. Исторические сообщения не удаляются. После обновления
страницы Swift-клиент убирает локальный cache ответов для обновлённых записей.
