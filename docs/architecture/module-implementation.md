# Модули, слои и карта реализации

## Сборки

`configs/dotnet/LifeTracker.slnx` содержит текущие backend-проекты. Правило размещения нового модуля (`<module>` — имя каталога в нижнем регистре, `<Name>` — имя сборки):

- `src/domain/shared/LifeTracker.Kernel` — общие идентификаторы, без EF/HTTP/DI.
- `src/application/shared/LifeTracker.Application.Abstractions` — порт IUtcClock; новые общие абстракции добавляются только при реальном использовании.
- `src/domain/<module>/LifeTracker.<Name>.Domain` — агрегаты и чистые политики.
- `src/application/<module>/LifeTracker.<Name>.Contracts` — опубликованные commands/query DTO и интерфейсы сценариев; primitives/kernel только.
- `src/application/<module>/LifeTracker.<Name>.Application` — handlers/use cases и порты конкретного модуля.
- `src/infrastructure/<module>/LifeTracker.<Name>.Infrastructure` — persistence и внешние адаптеры этого модуля; ORM не является обязательным для каждого репозитория.
- `src/infrastructure/shared/LifeTracker.Infrastructure.Shared` — connection/UoW, schema migration, media store, job/outbox plumbing; не бизнес-правила.
- `src/presentation/api/LifeTracker.Api` — HTTP endpoints, transport DTO, middleware; зависит от application contracts.
- `src/bootstrap/host/LifeTracker.Host` — composition root и host services; связывает порты с реализациями.
- Будущий Telegram-интерфейс размещается в `src/presentation/telegram/`; не получает отдельную authoritative базу. Папки и проекты ещё не созданы.

Текущие предметные модули backend — State и Journal; shared содержит общие типы/адаптеры. Operations — служебный модуль с чистой политикой повторов в Domain и durable queue в Infrastructure, не универсальный DomainService. Profile, Character, Insights, Nutrition, Finance, Investments, Quests и Notifications — целевые модули последующих этапов; отдельные проекты заранее не создаются.

Нативный клиент также имеет пять слоёв: `src/domain/macos/LifeTrackerDomain`, `src/application/macos/LifeTrackerApplication`, `src/infrastructure/macos/LifeTrackerInfrastructure`, `src/presentation/macos/LifeTrackerPresentation`, `src/bootstrap/macos/LifeTrackerDesktop`. Application-пакет сохраняет публичный модуль LifeTrackerClient; presentation содержит наблюдаемые модели и LifeTrackerUI. Точная структура — [repository-layout.md](repository-layout.md).

## Направление ссылок

Domain → Kernel. Contracts → Kernel (только если ValueObject является стабильной частью контракта, иначе primitives). Application → own Domain/Contracts + Application.Abstractions + явно разрешённые соседние Contracts. Infrastructure → own Application/Domain + Infrastructure.Shared. API → application Contracts; Host → API/Application/Infrastructure как composition root; UI/Telegram → application contracts/transport DTO. Cycles запрещены. Infrastructure не используется Application через service locator.

Планируемые cross-module вызовы: Character.Application → State.Contracts (query current state); Journal.Application → State.Contracts (record extracted estimate) / Insights.Contracts (accepted evidence intent); Quests.Application → Character.Contracts (effect command); Finance.Application → Notifications.Contracts (intent). Это целевая схема, а не разрешение добавлять произвольные текущие ссылки: реальные исключения перечислены и проверяются архитектурным checker. Длинные асинхронные зависимости — outbox, не круговой синхронный вызов. Investments получает financial source events через контракт, не изменяет бюджетную категорию.

## Целевая карта классов и портов

Таблица описывает дизайн следующих этапов, а не перечень готовых классов. В текущем State реализованы AssessmentRevision, Score, BalancePolicy, RecordAssessmentsHandler, ReviseAssessmentHandler, CurrentStateQuery, AssessmentHistoryQuery и IStateRepository. В Journal — JournalMessage, AcceptJournalTextHandler, CorrectJournalMessageHandler, feed/history queries, review/store и их persistence-порты. Реальные ИИ, голос, питание и финансовые адаптеры пока не квалифицированы.

| Модуль | Domain | Application | Infrastructure |
| --- | --- | --- | --- |
| State | Assessment, AssessmentRevision, Score, BalancePolicy, SourceSelectionPolicy | RecordAssessmentHandler, ReviseAssessmentHandler, CurrentStateQuery; IAssessmentRepository, IClock | SqliteAssessmentRepository, AssessmentMap |
| Character | ExperienceLedger, AttributeProjection, EffectReversalPolicy | GetCharacterHandler, ApplyEffectHandler; IGameEffectRepository | SqliteEffectRepository |
| Journal | Conversation, Episode, Person, ExtractionDecision | AcceptMessageHandler, ProcessVoiceHandler, DecideExtractionHandler, MergePersonHandler; ITranscriber, IExtractionGateway, IMediaStore | WhisperAdapter, MessageRepository, MediaFileStore |
| Insights | Interpretation, EvidenceBasis, ConfidencePolicy | RetrieveContextHandler, BuildInterpretationHandler, ReviseEvidenceHandler; IContextIndex, IInferenceGateway | Fts5ContextIndex, LlamaAdapter, DependencyRepository |
| Nutrition | Meal, Portion, NutrientRange | IdentifyMealHandler, RevisePortionHandler; IFoodCatalog, IVisionGateway | LocalFoodCatalog, VisionAdapter |
| Finance | Money, LedgerJournal, Reserve, MonthPlan, MonthClosing | IngestFinancialBatch, ProposePlan, ApprovePlan, CloseMonth; IFinancialSource | TBankReadAdapter (qualification), LedgerRepository |
| Investments | Position, CorporateAction, CalculationCoverage | ReconcilePortfolio, CalculateReturn, GetTaxLedger | BrokerEventRepository, PriceSourceAdapter |
| Quests | QuestOccurrence, LoadBudget, QuestAssignmentPolicy, CompletionPolicy | PlanQuestsHandler, RecordOutcomeHandler, WeeklyAdaptationHandler; IQuestCandidateGenerator | LlamaQuestAdapter, QuestRepository |
| Notifications | NotificationIntent, ReminderQuota, QuietHoursPolicy | PlanDeliveryHandler, DeliverHandler; IChannelDelivery | MacNotificationBridge, TelegramDeliveryAdapter |

Эти классы не обязаны иметь по одному интерфейсу. Интерфейс появляется на заменяемой внешней границе. Порт репозитория выражает сценарий/агрегат, не universal CRUD на каждую таблицу. Методы cancellation-aware, deadline передаётся в adapters. ORM entities и endpoint DTO не являются доменными сущностями.

## Тестовая структура

Текущие уровни: `tests/unit/backend`, `tests/integration/backend`, `tests/architecture/backend`, `tests/e2e/api`; общие fixtures/builders/object mothers и port contracts — `tests/support/backend`. SwiftPM harness-пакеты отделены от продукта: `tests/unit/macos` и `tests/integration/macos`. Интеграционный набор запускается с реальным Core; тихий пропуск live cases запрещён. Отдельный XCUITest target не реализован и не подменяется HTTP E2E.

Product fake и production adapter проверяют одинаковые значимые port semantics. Будущие модели ИИ тестируются через schema/corpus и отдельно actual runtime, не mock-only acceptance. Пороги и область измерения — [coverage-policy.md](../quality/coverage-policy.md), стратегия — [testing-strategy.md](../delivery/testing-strategy.md).

## SOLID guards

SRP: контроллер без формулы, handler без SDK-парсинга, repository без назначения награды. OCP: новый адаптер не меняет policy. LSP: общий port contract включает not-found, revision conflict, cancellation и transaction semantics. ISP: read/query и write ports разделять по реальным клиентам. DIP: import graph/assembly reference tests блокируют зависимости внутрь неправильной стороны; composition root — единственное точечное исключение.
