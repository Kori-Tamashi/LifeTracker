# 🌿 Текущее исполнение

## Beta.5 «Наблюдения и основания» — опубликована

[Релиз v0.1.0-beta.5](https://github.com/Kori-Tamashi/LifeTracker/releases/tag/v0.1.0-beta.5)
выпущен из `37986fb8ff72ca43ca973331b289422a64d18ee7`. Ручная приёмка — 12/12;
результаты и ограничения сохранены в [протоколе](../releases/beta.5-acceptance.md).
Реализован D-013: точные цитаты, идентичность эпизодов, подтверждающие и
противоречащие основания, атомарные команды и пересчёт после исправлений.
Автоматический extractor не включён, Q-AI-TEXT остаётся открыт.

- [Linux CI](https://github.com/Kori-Tamashi/LifeTracker/actions/runs/52632035337):
  7/7 success. По решению владельца этого достаточно для интеграции.
- [CD](https://github.com/Kori-Tamashi/LifeTracker/actions/runs/52632929276):
  все jobs success. Один стандартный macos-26 runner выполнил сборку, Swift lint,
  unit/integration с отдельными порогами покрытия, architecture, E2E и проверки
  установленного пакета до запечатывания и публикации тех же байтов.
- CircleCI, launcher и ручные токены исключены. Используются стандартные
  GitHub-hosted ubuntu-24.04 и macos-26; workflow закреплён на `2252ea3`.
- Main `fdb3d76` независимо сравнён с детерминированным продуктовым деревом:
  168 файлов, engineering-материалы исключены. Подпись и структура скачанного
  приложения прошли проверку.
- ZIP SHA-256: `7cbc3909ebc90552b481e3ceadc4f516aa4480e0eb4c181dd2c5bd4d4d919bd0`.
- [PR #69](https://github.com/Kori-Tamashi/LifeTracker/pull/69) слит в develop
  как `6a69f7e` после CI `52634578337` (7/7 success). Достижимость исходника
  релиза из develop проверена. Существующие релизы и assets не заменялись.

Следующий продуктовый этап выбирается из согласованной бизнес-очереди;
этот выпуск не объявляет полные R1/R2 или качество экспериментального ИИ готовыми.

## Исторический отчёт до beta.4

Инженерный статус обновлён 15 декабря 2026 года, Москва. Приведённые ниже доказательства продуктовой поставки относятся к 2 декабря 2026 года. Опубликована [v0.1.0-beta.2](https://github.com/Kori-Tamashi/LifeTracker/releases/tag/v0.1.0-beta.2); её тег и архив сохраняются. Инженерные PR [#34](https://github.com/Kori-Tamashi/LifeTracker/pull/34) и [#35](https://github.com/Kori-Tamashi/LifeTracker/pull/35) слиты в develop. Продуктовый источник `e10642a` прошёл полный [CI develop](https://github.com/Kori-Tamashi/LifeTracker/actions/runs/46853157921), попытка 2, на Linux/macOS. Скачанный кандидат независимо проверен: подпись, provenance и SHA-256 ZIP `2899d63bd3b3d359d37d08336de439b61d19385f3fcc9f97b6f9bc944539f505` совпали.

Продуктовый main опубликован через [CD showcase №2](https://github.com/Kori-Tamashi/LifeTracker/actions/runs/46859746906): коммит `d8c91c8`, 143 файла, дерево `77304fa22dcd218dbb4493f63af2630d303f6d38`. Сравнение с детерминированным allowlist прошло; канонический `.gitignore` сохранён. README с логотипом и обоими скриншотами просмотрен на GitHub. Первый [CI витрины](https://github.com/Kori-Tamashi/LifeTracker/actions/runs/46760123768) и [полная проверка текущего main](https://github.com/Kori-Tamashi/LifeTracker/actions/runs/46860210031), попытка 3, прошли. Отменённые без runner jobs повторялись; пропуски не засчитывались как успешная квалификация.

«Реализовано», «локально проверено», «принято» и «выпущено» — разные состояния. Рефакторинг не закрывает весь R1/R2 и не создаёт новый релиз. Исторические записи перенесены в [архив статусов](history/status-before-refactoring.md); [progress](progress.md) остаётся историей результатов.

## Что уже проверено

| Область | Подтверждённый результат | Ограничение |
| --- | --- | --- |
| State | Самооценки, баланс, история, ревизии; Domain/Application и реальный SQLite/API | Полные R1 performance/OS gates отдельно |
| Journal | Текст, исправления, история версий, durable replay; review/store и правила evidence | Реальный ИИ-собеседник, голос, память и retention не квалифицированы |
| macOS | Персонаж и дневник, owned Core, menu bar, offline copies; реальные файлы/процессы | Реальный login/sleep/orphan и полная UI-приёмка не заменяются процессными тестами |
| Архитектура | Пять видимых слоёв; 16 .NET проектов и 5 Swift packages / 6 modules; отрицательные fixtures | Наличие папок дополняется проверкой реальных ссылок |
| Пирамида | 121 .NET unit, 160 integration, 6 architecture; 25 Swift unit, 46 integration; 115 tooling tests; отдельные owner E2E | Все прежние сценарии сохранены; число тестов не равно готовности продукта |
| Покрытие | Каждый backend-модуль проходит unit 90% / integration 75%; Swift 100% Domain / 99,35% Application / 94,85% Infrastructure | [Измерения и область отчётов](../quality/coverage-policy.md); ветви и мутации — отдельные сигналы |
| Критические правила | 8/8 reviewed mutants killed, baseline проходит | Не mutation coverage всей кодовой базы |
| Передача сборки | Восстановлены 29 build-каталогов из архива; .NET/Swift/E2E/backup прошли без компиляции; подпись сохранена | Локальный proof не подменяет полный remote CI |
| Поставка | Self-contained Core, лицензии runtime, минимальный пользовательский ZIP; реальные синтетические скриншоты | Новая поставка подготовлена для будущих версий; опубликованная beta.2 не меняется |
| CI/CD | Два workflow; полный инженерный CI и CI опубликованного main прошли, CD проверил кандидат и обновил main без компиляции, cleanup удалил завершённые ветки | Серверные rulesets отсутствуют: workflow gates не означают серверный запрет ручного обхода |

GUI на отдельном QA-профиле подтвердил сохранение заметки, очистку формы, исправление до версии 2 и просмотр обеих версий; после полного выхода QA и его Core остановлены. Это ограниченная регрессия интерфейса, а не полный OS acceptance. Личные профили и установленная beta не использовались.

## Правила работы и ближайшая очередь

Продуктовая часть F1–F7 [плана рефакторинга](refactoring-plan.md) прошла квалификацию: remote gates, фактическая доставка CD, независимая проверка product tree и итоговый аудит подтверждены. Итоговый аудит интегрирован через [PR #36](https://github.com/Kori-Tamashi/LifeTracker/pull/36); полный [CI develop](https://github.com/Kori-Tamashi/LifeTracker/actions/runs/49132413459) коммита `721e249` прошёл. Повторная публикация main и новый релиз для инженерного отчёта не нужны. Канонические правила — [ветки и выпуск](repository-workflow.md), [CI/CD](ci-design.md), [покрытия](../quality/coverage-policy.md) и [публикация](publication-policy.md).

После этого возвращаемся к бизнес-очереди: квалификация извлечения дневника и локального/явно выбранного внешнего провайдера, затем следующие принятые этапы. Автоматический бюджет зависит от Q-TBANK; при отсутствии бесплатного устойчивого источника он откладывается без подмены ручным вводом. Steam остаётся поздним расширением. Apple/Screen Time, Telegram, питание и квесты не объявляются реализованными этим циклом.

Исследование текущего Qwen3.5-9B Q4_K_M / v3-owner-binding config завершено [решением об отклонении](../research/catalogue-control-decision.md). Последний заранее зафиксированный overlap/lines control дал соответственно valid 16/17 и 16/17, relations 13/17 и 12/17, anchored/binding 11/17 и 12/17; ни один arm не прошёл полный gate. Новых prompt/schema/input итераций этой конфигурации не будет. Полные raw reports и прежние scores сохранены. Неоднозначность ob05 отмечена отдельно; другие провалы также мешают приёмке.

Исследовательский стенд включает [grounding/identity](../research/extraction-grounding-contract.md), [v2 rules и coverage](../research/grounded-identity-v2.md), [owner-binding](../research/owner-binding-contract.md) и [v3 model evaluation](../research/owner-binding-model-evaluation.md). История ранних измерений: [modality v3](../research/modality-v3-result.md), [9B comparison](../research/modality-9b-comparison.md), [v4](../research/modality-v4-experiment.md), [controls](../research/decoding-controls.md), [json-text](../research/json-text-full-result.md), [identity v1](../research/grounded-identity-evaluation.md), [v2 run](../research/grounded-v2-run.md). Это developer evidence, не production qualification; semantic_verified=false и обязательный review сохраняются.

[PR #53](https://github.com/Kori-Tamashi/LifeTracker/pull/53) добавил [протокол и результаты Ministral 3 8B Q4_K_M](../research/next-extraction-candidate.md). Локальный рантайм обработал весь [development corpus v2](../research/owner-annotation-review.md). Валидность 16/17, точность связей и цитат 14/17, точность привязки к человеку и эпизоду 13/17. Одна метка владельца оказалась неподтверждённой, один ответ не прошёл валидацию. Для допуска требовалось 17/17 по каждому критерию и отсутствие таких ошибок. [CI PR #53](https://github.com/Kori-Tamashi/LifeTracker/actions/runs/50277307956) прошёл 13/13 заданий.

Повторная офлайн-валидация 17 сохранённых ответов по JSON Schema v3 дала 16/17. Схема выявила пустое утверждение в ob08. Три остальных ошибки привязки прошли схему, в том числе ложная атрибуция владельцу в ob07. Следующий эксперимент должен раздельно оценить отбор события и доказательную привязку к человеку. Одна лишь схема не устраняет семантические ошибки. Поиск по принятым записям можно развивать параллельно и проверять по порогу recall@8 ≥ 0,90, сохраняя изоляцию профилей. Независимая выборка ещё не использована. Выключенный production extractor и открытый Q-AI-TEXT остаются условиями статуса R2.

Общий процент готовности и дата полного R1 не вычислены. Исторические трудозатраты unknown; [освоенный объём](execution-measurement.md) требует согласованного baseline, правил приёмки и фактических затрат. Очередь runner не считается временем компиляции или дефектом продукта.

## Текущий исследовательский срез памяти после beta.5

PR #71–#73 интегрированы; SQL point-read оптимизация находится в develop
`ddd43eb`, его [Linux CI](https://github.com/Kori-Tamashi/LifeTracker/actions/runs/52743118604)
успешен. [Протокол памяти](../research/journal-retrieval-qualification.md)
содержит синтетические HTTP/structured-reply/entailment результаты.
Qwen3.5-9B: development 17/17, свежий validation 29/32 (три ложных отказа),
replay остановил причинное усиление, но пропустил неподтверждённое уточнение.
Это не допуск production verifier и не завершение Q-AI-TEXT.

Интеграционный исследовательский PR сохраняет инструменты и raw evidence;
изменения промпта/пакета memory в продукте из него исключены. Оригинальная
ветка экспериментов сохраняется локально для воспроизводимости. Измеренные
source SHA относятся к исходным локальным коммитам; публикационный API может
создать другую commit identity при том же проверенном дереве. Срез не меняет
версию приложения и не разрешает релиз. Ближайший продуктовый gate —
подтверждение фактов и соответствие ответа вопросу на новых сквозных случаях,
затем бюджет моделей, пользовательская приёмка и выпуск через CI/CD.

PR #74 исследовательского среза слит как `af333d38` после 7/7 успешных jobs
[CI](https://github.com/Kori-Tamashi/LifeTracker/actions/runs/52860685889).
Разрешённый дополнительный Qwen reasoning-profile control не прошёл общий
AND gate: validation 31/32, combined replay 6/8; отдельный adequacy 16/16
не компенсирует эти провалы. Медиана adequacy выросла до 14,49 с на запрос.
Полные raw результаты и решение сохранены в протоколе. Этот профиль не
принимается в продукт; новые модельные итерации ожидают указания владельца.

## Выбор следующего локального проверяющего

Владелец подтвердил сохранение бизнес-требования и разрешил другого кандидата.
[Выбор и протокол NLI](../research/local-nli-candidate.md) сравнивают два
mDeBERTa и XLM-R по опубликованным артефактам. Два mDeBERTa проверены локально
с pinned hashes: 2mil7 не прошёл p≥0,90 на совпадающей паре; mnli-xnli верно
дал три бинарных supported решения, но ошибся neutral/contradiction и не
прошёл заранее заданный трёхклассовый gate. Корпуса 17/32 не запускались,
их качество неизвестно. Полные raw preflight сохранены.
Порог не снижался, нейтральный класс не удалялся. После двух неуспехов новые
вызовы остановлены до решения о протоколе или другом кандидате. Бизнес-цель
и необходимость отдельной проверки достаточности ответа остаются прежними.

PR #76 интегрирован в develop как `4db3626` после 7/7 успешных jobs
[CI](https://github.com/Kori-Tamashi/LifeTracker/actions/runs/52931795460).
Владелец разрешил binary preflight с прежними p≥0,90 и 49/49.
Он прошёл, но полный корпусный контроль mDeBERTa-mnli-xnli дал 12/17 и
25/32 с 12 ложными допусками; качество неприемлемо. Кандидат в проверенном
представлении отклонён, все raw входы и результаты сохранены. Ограничения
бизнес-задачи не сокращены, production extractor/verifier остаются выключены.

[PR #77](https://github.com/Kori-Tamashi/LifeTracker/pull/77) интегрирован как
`fbd3f1b8` после 7/7 успешных jobs CI. Следующий
[BGE-M3 zeroshot control](../research/bge-nli-candidate.md) проверил другую
базовую модель с native binary output: 15/17 и 28/32, один ложный допуск и
пять ложных отказов. Gate 49/49 не пройден, все raw результаты сохранены.
После двух неуспешных корпусных кандидатов новые вызовы остановлены до
указания о следующем этапе. Production режим и релиз остаются закрытыми.

## Разрешённая архитектура общих весов LLM

Владелец разрешил единую локальную LLM для генерации и проверки в бюджете
10 ГБ. [ADR-015](../architecture/decisions/ADR-015-shared-local-llm.md) и
[протокол Gemma](../research/shared-local-llm.md) сохраняют полное
бизнес-требование. Inventory с Gemma 3 12B IQ3_M, BGE retrieval, ASR,
Python/runtime, приложением и резервом данных 250 МБ — 9,84 ГБ; фактический
новый установщик ещё не проверен. Веса загружены/хешированы, обе роли
выполнены одним inference-процессом.

Первый общий профиль не прошёл качество: entailment 15/17 и 30/32
(четыре ложных допуска), adequacy 15/16 (один ложный допуск); из восьми
новых ответов семь прошли самопроверку, но desk review выявил проблемы
атрибуции первого лица. Полные raw результаты и первый технический сбой
API alignment сохранены отдельно. Код приложения и версия не менялись.
Следующий шаг — заранее зафиксированный evidence-first контроль с прежними
жёсткими критериями, затем независимая выборка и полная приёмка перед релизом.

## Evidence-first профиль: качество не принято

Владелец разрешил точные полные цитаты до verdict и свежий замороженный
контроль при прежнем бюджете 10 ГБ. [Протокол](../research/evidence-first-verification.md)
и [результат](../research/evidence-first-results.md): известный entailment
36/49, adequacy 7/16; свежие entailment 20/26 и adequacy 6/12. Все невалидные
ответы остаются в знаменателе. На свежих текстах сохранились потеря атрибуции
чужой речи и подмена отсутствия сведений отрицательным фактом.

Один общий процесс завершил все запланированные фазы и остановлен. Генерация
8/8 прошла citation contract, verifier принял 3/8; все три имеют проблему
первого лица в bare display_text. Критерии и pinned inventory 9,84 ГБ
с резервом 250 МБ сохранены; реальный новый установщик не квалифицирован.
Второй общий профиль отклонён. Новых модельных итераций после двух неуспехов
нет до указания владельца о следующем направлении. Бизнес-цель остаётся
активной; production режим и следующий релиз закрыты качеством.

## Native retrieval освободил бюджет для следующей общей LLM

Владелец разрешил перераспределение бюджета; ожидание направления после #80
снято. [CI develop](https://github.com/Kori-Tamashi/LifeTracker/actions/runs/53209828978)
коммита `43f15cd` прошёл 7/7. [Протокол native BGE](../research/native-retrieval-protocol.md)
и [результат](../research/native-retrieval-results.md) подтвердили без site-packages:
53/53 token IDs совпали, minimum cosine=0,999648; настоящий Core/SQLite сохранил
recall@8=1,00 на 35/16, 1035/16 и новом 11/8 без нарушений изоляции.

Экономия retrieval weights/tokenizer/ML-зависимостей — 2,52 ГБ. С Python
framework, ASR/VAD, app/runtime, bridge, notices reserve и data reserve 250 МБ
проектируемый комплект с общей Ministral 3 14B Q4_K_M — 9 905 137 203 байта.
Это проекция: 14B ещё не квалифицирован и новый installer не проверен.
Следующий конкретный этап — frozen quality-прогон 14B с прежними 49/49,
16/16 и численным floor 0,90, новыми ответами и независимым контролем,
затем полная продуктовая квалификация. Ресурсный успех не включает production
и не закрывает Q-AI-TEXT или следующий релиз.


## Общая локальная LLM: следующий кандидат

Два профиля Ministral14B не прошли строгие gates: [первый результат](../research/shared-ministral14b-results.md), [канонические цитаты](../research/ministral14b-canonical-results.md). Последний дал46/49 обязательных entailment и11/16 adequacy; production off, semantic_verified=false. Владелец разрешил публикацию только сводок, полные API-отчёты остаются локально.

Следующий замороженный кандидат — [Qwen3-14B IQ4_XS](../research/shared-qwen3-14b-protocol.md), проекция полного состава9 776 274 451байт с250МБ данных. Это допуск к измерению, не квалификация;49/49,16/16,score≥0,90, все регрессии и независимая приёмка сохраняются. Новый релиз пока не разрешён результатами качества.


## Qwen3-14B IQ4_XS: результат

[PR #82](https://github.com/Kori-Tamashi/LifeTracker/pull/82) слит в develop4c8ccf5 после7/7success;CI develop53286108105 также7/7success. [Замороженное испытание](../research/shared-qwen3-14b-results.md) завершено:45/49 обязательных entailment и5/16 adequacy, общий корпус109/145correct с21invalid,2falseaccept и13falsereject. Все148 labeled cases и23generated checks пересчитаны по локальным оригиналам; модель остановлена. Generation16/16 прошла citation/developer review, self-check принял6/16; это не независимая приёмка и не отмена отказа verifier.

Публикуется только сводка, API-отчёты остаются локально. Бюджет9 776 274 451байт остаётся проекцией, упаковка/RAM не приняты. Кандидат отклонён;production off,semantic_verified=false,Q-AI-TEXT и релиз открыты. Следующий шаг — предрегистрация другого артефакта≤10ГБ без ослабления49/49,16/16 иscore≥0,90.


## Qwen3.5-9B Q6_K: замороженное испытание

[PR #83](https://github.com/Kori-Tamashi/LifeTracker/pull/83) слит после7/7CI;developec6c6d9прошёлCI53288612480. [Другой артефакт Q6](../research/shared-qwen35-q6-results.md) испытан:46/49 обязательных entailment,12/16 adequacy;corpus128/145correct,137valid,8invalid,0falseaccept,9falsereject. Все148 labeled cases и33generatedchecks пересчитаны по локальным оригиналам. Generation16/16citationvalid;developer review14pass/1fail/1unproven,self-check принял12/16,включаянеподтверждённыйspeakerbinding. Модель остановлена.

Бюджет9 624 363 027байт остаётся проекцией. Заранее заданная граница близости не выполнена;улучшение/дообучение не начиналось,контрольные inputs не стали train. Только сводка и хеши публичны,API-ответылокально. Кандидат отклонён,production off,semantic_verified=false;новый релиз не разрешён. Следующая веха — проверяемое направление защиты speaker binding/adequacy в тех же10ГБ,безподстройкипод145известныхконтролей.


## Передача проверенного source snapshot

[PR #84](https://github.com/Kori-Tamashi/LifeTracker/pull/84) слит в develop4590fbe после7/7CI53319208313. Следующий продуктовый дефект — потеря полного исходника/автора между SQLite-проверкой evidence и генератором — исправлен [на границе поиска](../research/journal-source-snapshots.md). JournalSearchHit сохраняет проверенный JournalMessage snapshot отдельно от Candidate.Subject/person/episode;новых SQL-запросов и миграций нет. Journal integration-модуль:72/72,0skip;lockedbuildбезwarnings/errors.

Legacy prompt ещё не использует snapshot и по-прежнему требует замены/квалификации. Это не исправление качества Q6 и не снятие49/49,16/16,Q-AI-TEXT/independent/product gates. Следующий шаг — полный source payload с provenance и явным budget-refusal вместо молчаливой обрезки. Production AI остаётся выключенным,новый релиз не объявляется.
