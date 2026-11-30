# ADR-008: первый Journal store в общей базе ревизий

Статус: принято для D-012.2a, 30 ноября 2026 года. Область — внутренний repository, не новый публичный API и не законченный R2.

## Контекст

В общей SQLite уже есть profiles, entities, revisions и source_events с транзакциями/foreign keys. Normative schema предусматривает typed conversations/messages/extractions позже. Добавление отдельной authoritative базы нарушило бы модульный монолит; новая миграция без готового upgrade/recovery пути сломала бы открытие существующих beta-профилей.

## Решение

Первый persistence срез использует существующие entities/revisions и source_events. Entity kinds: journal.conversation, journal.message, journal.extraction. Conversation/message тела имеют format=1; extraction writer использует format=3 с обязательными InputMessageRevision и Candidate.Modality по [ADR-011](ADR-011-claim-modality.md). Reader сохраняет поддержку format=1/2: input revision 1 для format=1, неизвестная модальность без автоматического повышения до события. Используются private infrastructure DTO. Domain не сериализуется напрямую и не зависит от JSON/EF. Гидратация ExtractionRevision повторно проверяет lifecycle; evidence восстанавливается из реального owner-message revision, а сохранённая цитата сверяется с текстом.

Review в одной immediate SQLite transaction повторно проверяет receipt/fingerprint, expected revision, допустимость перехода и текущие источники; затем обновляет pointer, добавляет history и source-event receipt. Повтор после потери ответа возвращает первый receipt. Ошибка после записи revision, но до receipt, откатывает всё. Один SqliteStore/connection gate остаётся владельцем записи; runtime DDL/EnsureCreated и новая БД не появляются.

Инициализация conversation/message/proposal идемпотентна по явному ID и точному payload. Изменённый payload под тем же ID — конфликт. Owner/assistant и conversation/profile scope проверяются на хранении. Source event должен относиться к owner-message данного разговора. Подменённая цитата, чужое сообщение или неизвестная версия envelope дают отказ.

## Границы и последствия

Это этап реализации внутри baseline, не замена окончательной typed схемы. При реальной потребности в индексированных queries/constraints добавляется versioned миграция/materialization typed таблиц и новый общий контракт адаптеров. Нынешние JSON queries не объявляются квалифицированными по большим объёмам, pagination или RAG token/ranking budget.

D-012.2b добавляет исправление текущего owner-message с expected revision: новый snapshot сообщения, dependent stale revisions и correction receipt записываются одной immediate transaction. SourceEventId и исходное время сообщения сохраняются; время correction — recorded_ms новой revision. Зависимость проверяется по цитируемой версии и по версии входного сообщения модели, даже если оно не цитировалось. История не переписывается; повтор возвращает первую квитанцию. Format=1 proposals читаются и безопасно повторяются через semantic normalization, format=2 без InputMessageRevision отвергается. Нельзя исправлять assistant-message, чужой профиль или создавать no-op revision. Хранение полного текста не выдаётся за завершённую retention/deletion policy; очистка и Evidence-перенос требуют отдельного шага до полного R2.

D-012.3 подключает Host/API для синхронного text intake/read; D-012.4 добавляет ограниченную ленту и macOS текстовый UI по ADR-010. LLM и HTTP review/correction ещё не подключены. Установленный клиент и личные профили не открываются новым repository автоматически. Схема/EF migration history/user_version не меняются. Реальная synthetic backup/restore проверяет сохранность Journal envelopes в общей БД; это не полный R2 restore/performance gate.
