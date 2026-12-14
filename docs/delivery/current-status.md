# 🌿 Текущее исполнение

Контрольная дата: 2 декабря 2026 года, Москва. Опубликована [v0.1.0-beta.2](https://github.com/Kori-Tamashi/LifeTracker/releases/tag/v0.1.0-beta.2); её тег и архив сохраняются. Инженерные PR [#34](https://github.com/Kori-Tamashi/LifeTracker/pull/34) и [#35](https://github.com/Kori-Tamashi/LifeTracker/pull/35) слиты в develop. Продуктовый источник `e10642a` прошёл полный [CI develop](https://github.com/Kori-Tamashi/LifeTracker/actions/runs/46853157921), попытка 2, на Linux/macOS. Скачанный кандидат независимо проверен: подпись, provenance и SHA-256 ZIP `2899d63bd3b3d359d37d08336de439b61d19385f3fcc9f97b6f9bc944539f505` совпали.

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

Стенд независимой оценки модальности v3 интегрирован через [PR #37](https://github.com/Kori-Tamashi/LifeTracker/pull/37); [CI develop](https://github.com/Kori-Tamashi/LifeTracker/actions/runs/49141944502) коммита `6aba3c7` прошёл на обеих платформах. Три [измеренных прогона v3](../research/modality-v3-result.md) на новом корпусе из 60 synthetic случаев завершены: каждый дал 60/60 valid, TP/FP/FN 50/9/11, precision 0.8475, recall 0.8197; owner-affirmed-occurrence precision 0.6667. Результат unqualified, runtime остановлен. Корпус теперь использован; [Исследовательское сравнение 9B](../research/modality-9b-comparison.md) на использованном corpus дало precision/recall 0.8852, owner precision 0.8750: допуска нет. [Ограниченный эксперимент v4](../research/modality-v4-experiment.md) завершился неудачей: valid 59/60, precision 0.8485, owner precision 0.6154. V4 не выбран; новый holdout не расходуется. [Диагностика на шести controls](../research/decoding-controls.md) воспроизвела отказ evidence: модель перефразирует цитату; галлюцинации нейтрального случая исчезли уже при добавлении текста schema. V4/json-text дал 5/6 exact, но дубли сохранились. [Полный v4/json-text прогон](../research/json-text-full-result.md) дал precision 0.9661 / recall 0.9344, но valid 59/60 и owner precision 0.8889: критерии не выполнены. Prompt-only цикл прекращён; следующий срез — исследовательский контракт source-owned evidence и явных субъектов/эпизодов с unknown, без production extractor и нового holdout. Полный Q-AI-TEXT остаётся открытым.

Общий процент готовности и дата полного R1 не вычислены. Исторические трудозатраты unknown; [освоенный объём](execution-measurement.md) требует согласованного baseline, правил приёмки и фактических затрат. Очередь runner не считается временем компиляции или дефектом продукта.
