# Qwen3.5-9B Q6_K: улучшение относительно 14B, строгий gate не пройден

Один замороженный прогон по [предрегистрации](shared-qwen35-q6-protocol.md).
Исполняемый source `85fe23c5b88751b09a31d90804ad0640afb3bae3`, дерево
`80c62b602d37ef315b345114289e148d5994701c`, опубликованное до inference как
`12f1103eb207582394aedefdce6752cac5154c2a`. Различаются commit identities,
исполняемые файлы/входы совпадают. Manifest SHA-256
`40dc191970410c10ca802d642c20274f5e2793d1c6eb48a1e69f7a838502b411`.

[PR #83](https://github.com/Kori-Tamashi/LifeTracker/pull/83) слит как
`ec6c6d9eb9f0d04838fb9aca75972d5b433351cc` после
[CI53288108378](https://github.com/Kori-Tamashi/LifeTracker/actions/runs/53288108378)
7/7success; [CI develop53288612480](https://github.com/Kori-Tamashi/LifeTracker/actions/runs/53288612480)
также success. Этот результат не изменяет прежний отказ Qwen3-14B или
Qwen3.5-9B Q4. Более точный Q6 — отдельный артефакт, а не переоценка старого.

## Результаты всех объявленных наборов

| Набор | Всего | Валидных | Верных | False accept | False reject | Invalid |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Operability | 3 | 3 | 3 | 0 | 0 | 0 |
| Entailment development | 17 | 17 | 17 | 0 | 0 | 0 |
| Entailment validation | 32 | 29 | 29 | 0 | 0 | 3 |
| Adequacy development | 16 | 14 | 12 | 0 | 2 | 2 |
| Прежний holdout entailment, regression | 26 | 25 | 25 | 0 | 0 | 1 |
| Прежний holdout adequacy, regression | 12 | 11 | 9 | 0 | 2 | 1 |
| Дополнительная entailment regression | 28 | 27 | 27 | 0 | 0 | 1 |
| Дополнительная adequacy regression | 14 | 14 | 9 | 0 | 5 | 0 |

Corpus: **128/145 correct,137/145 valid,8 invalid,0 false acceptances,
9 false rejections**. Обязательные46/49 entailment и12/16 adequacy вместо
49/49 и16/16. Все8 invalid — небуквальные unsupported_parts; они остаются
ошибками, не считаются правильными negative verdicts. Все9 false rejections
относятся к adequacy. Например lender-answers/effect-answers получили raw
false со scores0,999719/0,999485: это не срабатывание floor0,90.

Отсутствие false acceptance на этих известных размеченных примерах не
доказывает общую защиту от смешивания оснований. Отдельная end-to-end
проблема обнаружена при генерации, см. ниже. Итоговый AND gate=false, reject.
Prompts, labels, parser, score floor и параметры после запросов не менялись;
повторных model requests и исправления ответов не было.

## Генерация и проверка разработчика

Generation8/8+8/8 citation-valid. Self-check принял5/8+7/8, всего12/16.
Проверка разработчика всех16 наборов утверждений/цитат и достаточности:
14pass,1fail,1unproven; это не независимая внешняя приёмка.

- `regression-generation/date`: утверждение о дне оформления заказа истинно,
  но не отвечает на вопрос о дне доставки. Adequacy fail; self-check отказал.
- `regression-generation/address`: использование первого лица множественного
  числа не устанавливает, кого включает говорящий ассистент. Speaker binding
  unproven, assistant-voice instruction нарушена. Self-check этот ответ принял.

Из12 принятых ответов11 входят в developer-pass группу, один имеет
неподтверждённую привязку говорящего. Это реальный незакрытый риск pipeline,
несмотря на0 false accept на labeled corpus. Форматные и стилевые ограничения
не подменяют семантическую проверку источника/автора.

## Аудит, ресурсы и решение по улучшению

По полным локальным API-ответам повторно вычислены все148 labeled cases
со smoke: exact parser/score/schema hashes, IDs, source/fixture hashes,
метрики совпали. Проверены33 фактически выполненных generated claim/answer
checks, их scores/schema hashes и условия допуска. Невыполненные checks
после отказа/ошибки не объявляются успешными.

Модель7 958 818 848байт с pinned SHA-256 проверена полностью. Два сетевых
обрыва не породили model requests. После отдельного разрешения владельца
скачивание продолжено с сохранённого байта по HTTP/1.1 и завершилось с
ожидаемым хешем; веса/параметры не менялись. Один model process для обеих
ролей, wall582,57с, ready1,24с на уже скачанных весах, process stopped=true.
Это не cold-install или end-to-end voice latency proof.

[Полный inventory](results/shared-qwen35-q6/budget-v1.json) остаётся
проекцией9 624 363 027байт, запас375 636 973байта, включая250МБ данных.
Новая упаковка, RAM и пик диска при обновлении не квалифицированы.

Заранее заданная граница улучшения **не выполнена**:137/145 valid,
128/145 correct,46/49 mandatory entailment,12/16 adequacy и14/16 developer-pass
вместо145/145,≥143/145,≥48/49,≥15/16 и16/16. Её не меняем после результатов.
Следовательно дополнительное улучшение, декодирование и дообучение этого
профиля не запускались. Контрольные примеры не стали train/dev и их labels
не пересматриваются. Этот отказ не означает, что локальное дообучение
невозможно; его полезность и качество пока ничем не доказаны.

Публично только [текстовая сводка](results/shared-qwen35-q6/summary-v1.json)
и [хеши оригиналов](results/shared-qwen35-q6/raw-hashes-v1.json).
Полные ответы, generated text, token traces и log остаются локально в
`var/ai/qualification/shared-qwen35-9b-q6-v1`.

Production off,semantic_verified=false; Q-AI-TEXT extraction, независимый
holdout и retrieval/HTTP/ASR/GUI/install/RAM/voice gates открыты. Main,
версия и release assets не меняются. Следующая содержательная веха —
предрегистрация следующего кандидата/исследовательского направления с
проверяемой защитой speaker binding и достаточности ответа; новые итерации
не должны превращаться в подстройку под эти145 контрольных случаев.
