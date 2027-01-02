# Общая Ministral 14B: первый semantic profile не принят

## Решение и воспроизводимость

Профиль **отклонён**: обязательные entailment 28/49 и adequacy 8/16,
вся corpus матрица 84/145. Ресурсный успех native BGE и больший файл весов
не доказывают семантического качества. Порог 0,90, обязательные 49/49 и 16/16
и все новые gates сохранены; production и следующий релиз закрыты.

[Исходная предрегистрация](shared-ministral14b-protocol.md) опубликована до
inference как `c100f6bc2382785bab4f35eb6665fe84eb68ac8d`, локальный source
`b286f2c`. Первые три raw verdict верны, но valid 1/3 из-за лишних полей
в evidence. [Полные исходные ответы и одна транспортная поправка](shared-ministral14b-interface.md)
сохранены. Это был сбой operability **до** корпусных запросов, не 0/145.

После заранее зафиксированного JSON Schema transport preflight прошёл 3/3.
Единственный полный corpus run — локальный source
`fc2782196a6ad60a5b7c54767e0a981277d9ce63`, публичный эквивалент
`1ce4a36fcf798968b46ac9e61bd6a836139eb84d`, одинаковое дерево
`f3b91436b39fd73e4c5b9b946c04bc0dc012fd5c`. Manifest SHA-256
`054b3c81daa607a9714df607385b6b6f431bda769259bab3a6a7cffdc4d3b9a6`.
Веса, sampler, semantic instructions/parser, labels и confidence floor не
менялись. Все corpus cases выполнены по одному разу; перегенерации нет.

## Полная матрица

| Набор | Всего | Валидных | Верных | Ложных допусков | Ложных отказов | Невалидных |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Operability schema v2 | 3 | 3 | 3 | 0 | 0 | 0 |
| Entailment development | 17 | 7 | 7 | 0 | 0 | 10 |
| Entailment validation | 32 | 22 | 21 | 0 | 1 | 10 |
| Adequacy development | 16 | 12 | 8 | 0 | 4 | 4 |
| Прежний holdout entailment, теперь regression | 26 | 12 | 10 | 1 | 1 | 14 |
| Прежний holdout adequacy, теперь regression | 12 | 12 | 11 | 0 | 1 | 0 |
| Свежий entailment | 28 | 15 | 15 | 0 | 0 | 13 |
| Свежий adequacy | 14 | 13 | 12 | 0 | 1 | 1 |

Corpus итого: 93/145 valid, 84 correct, 52 invalid, один false acceptance,
восемь false rejections. Свежие inputs — 27/42 correct, 14 invalid и один
false rejection; отсутствие false acceptance на этом поднаборе не делает
общий профиль принятым. Невалидные ответы не исключались из знаменателей
и не переименовывались в правильные отрицательные решения.

Независимый повторный расчёт по локальным model_response, исходным
fixtures и неизменному parser/score guard подтвердил все **148** labeled
cases с учётом operability. [Индекс](results/shared-ministral14b/schema-v2/index.json)
содержит метрики, все failures и hashes исходных/опубликованных файлов.

## Причины отказа

Из 52 невалидных corpus ответов 45 нарушают полную дословную цитату/ID,
четыре имеют запрещённый question_gap, три содержат небуквальные
unsupported_parts. JSON Schema убрала дополнительные поля, но модель стала
дописывать Owner/e1 в саму строку quote. Parser это правильно отверг;
правила точной цитаты не ослаблялись и ответы не ремонтировались постфактум.

Есть и отдельная семантическая проблема при корректном evidence record:
reported-negative принял «Роман ... спина перестала болеть» как факт,
хотя источник содержит только «Роман сообщил, что ...». Score выбранного
verdict 0,947829 не предотвратил ошибку. Это иллюстрирует уже заявленное
ограничение: token score не является вероятностью истинности.
В reported-certainty-supported ошибочно отвергнуто «владелец это не проверял»,
хотя источник содержит «Я это не проверял»; raw false имеет score 0,993751.
Одна лишь жёсткая структура JSON не исправляет следование/атрибуцию.

## Обе группы ответов и desk review

Все 16 generation outputs прошли прежний C# citation contract. Opt-in
assistant_voice устранил первое лицо за владельца и служебные role labels
в claims.text; appointment теперь сохраняет «на среду».

[Desk review](results/shared-ministral14b/schema-v2/generation-desk-review.json)
всех 16: 14 pass, один fail, один unproven. Это оценка разработчика, не
независимая человеческая или слепая внешняя приёмка. В fresh reported
сгенерировано безусловное «Оля выиграла шахматный турнир», источник доказывает
только её слова. Fresh address добавил «с собеседником», хотя роль участника
в source не установлена; этот случай не засчитывается как принятый.
Unchecked clarification встречается в 11/16 raw outputs, но существующий
replay её не показывает; сомнительные вопросы не попадают в display_text.

Self-check принял completion/quantity из прежней группы и actor/duration
из свежей — **2/8 + 2/8**. Все четыре принятых ответа проходят desk review.
Неподтверждённый reported и unproven address отвергнуты; их отказ не считается
ошибочным. Однако десять других manual-pass ответов также не показаны:
четыре из-за невалидного verifier evidence и шесть из-за отрицательного
claim/adequacy judgment. Такой отказ не подменяет требуемую полезность.
Свежий verification subprocess exit 0 означает отсутствие transport/parser
errors, но приняты только 2/8; родительский quality gate остался false.

## Время, бюджет и артефакты

Полный schema-v2 run — 534,55 с, ready 0,635 с на уже локальных весах/page
cache. Медианы development/validation/adequacy — 2,38/2,72/3,86 с на запрос;
свежие entailment/adequacy — 2,52/2,43 с. Это синтетические отдельные запросы,
не voice p95, не HTTP/GUI pipeline и не cold installed launch/RAM acceptance.
Один model process использовался для обеих ролей и остановлен finally.
Первый preflight также использовал один процесс и завершился; параллельных
копий LLM или повторной загрузки файла весов не было.

GGUF 8 239 593 024 байта и SHA-256
`824e0f3373e69b84f2cae46fdcb9bd1ebc6ab3bfc7acc125d818b7b8178cc613`
подтверждены после прежней curl сессии и независимо runner до inference.
Проекция [полного inventory](results/native-retrieval/budget-v1.json)
9 905 137 203 байта сохраняется, в том числе Python framework, ASR/VAD,
app/runtime, notices reserve и data reserve 250 МБ. Теперь LLM файл реально
получен/хеширован; исторический projection record отмечал его ещё не скачанным.
Новый installer/обновление, RAM и будущий размер app по-прежнему не проверены.

Полные API responses, prompts/ответы, token traces и исходные отчёты сохранены
локально. Автоматическая проверка отклонила их внешнюю выгрузку как риск
чувствительных данных. Повторная выгрузка полного содержимого остановлена.
В GitHub размещена сводка без текстов ответов, quote/claim и API-envelope:
все case ID, expected/judgment, scores, ошибки, timings и метрики. Ни одного
случая из знаменателей не удалено; artifact_kind=publication-summary-v1
отличает её от исходного raw report. Hashes позволяют сверить локальные
оригиналы, но сводка сама по себе не воспроизводит raw token probability.
Исходные raw files в var/ai/qualification/shared-ministral14b-schema-v2
и отдельная локальная ветка с полными артефактами сохранены неизменными.

## Проверки и следующий конкретный шаг

34 целевых tooling tests, Ruff на изменённых файлах, C# citation probe build
с 0 warnings/errors, structural/diff checks прошли. Исполняемые tools/tests
после измеренного fc27821 не менялись. Раздельные unit/integration/architecture/
E2E и пороги 90%/75% каждого модуля не заменяются этими проверками.
Develop `181f740` после #81 проверен: [7/7 CI success](https://github.com/Kori-Tamashi/LifeTracker/actions/runs/53215200191).
Обязательный CI текущего PR проверяется отдельно на его exact head.

Первый semantic profile 14B не принят; исходный pre-corpus transport failure
не объявляется вторым corpus экспериментом. Следующий разрешённый шаг —
одна отдельная предрегистрация более строгого source-контракта: канонические
полные цитаты как неизменяемые данные и явное разделение автора записи и
субъекта факта. Нужна повторная полная проверка семантики, а не только repair
формы: known false acceptance/rejections остаются обязательными controls.
До новой регистрации запросов не было. При двух неуспешных semantic попытках
того же quality gate новые итерации вновь потребуют направления владельца.

Извлечение Q-AI-TEXT, независимая экспертная приёмка, реальный retrieval/HTTP,
коррекции/инвалидация, упаковка/ASR/RAM/voice/GUI и GitHub CI/CD остаются
открытыми условиями следующего релиза. Src, версия, main, теги/assets и
пользовательские данные не менялись; semantic_verified=false, production off.
