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
