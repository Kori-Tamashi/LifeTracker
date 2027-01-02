# Второй 14B контроль: канонические цитаты, семантический gate не пройден

Локальный source `7eea70dab801f8229b9f61cfdb75f4eb2d28f0b9`,
[предрегистрация](ministral14b-canonical-protocol.md). Один заранее
зафиксированный прогон, без изменения weights/prompts/gold/порогов и
без перегенерации. Response schema фиксировала только исходные цитаты и
entailment gap=none; supported оставался свободным. Новые роли в model input
не добавлялись, источники не размечались по expected labels.

| Набор | Всего | Валидных | Верных | False accept | False reject | Invalid |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Operability | 3 | 3 | 3 | 0 | 0 | 0 |
| Entailment development | 17 | 17 | 17 | 0 | 0 | 0 |
| Entailment validation | 32 | 32 | 29 | 0 | 3 | 0 |
| Adequacy development | 16 | 15 | 11 | 0 | 4 | 1 |
| Прежний holdout entailment | 26 | 26 | 22 | 1 | 3 | 0 |
| Прежний holdout adequacy | 12 | 12 | 10 | 0 | 2 | 0 |
| Второй regression entailment | 28 | 27 | 22 | 0 | 5 | 1 |
| Второй regression adequacy | 14 | 12 | 10 | 0 | 2 | 2 |

Corpus: 121/145 correct, 141/145 valid, 4 invalid, 1 false acceptance,
19 false rejections. Все ошибки остались в знаменателе. Mandatory entailment
46/49 вместо 49/49, adequacy 11/16 вместо 16/16. Общее решение — reject.

По полным локальным API responses повторно вычислены все148 labeled cases
со smoke, exact quote checks, original score guard и per-case schema hashes.
Совпадение с сохранёнными метриками подтверждено. Все4 invalid относятся к
небуквальным unsupported_parts; ошибок копирования quote/ID и gap больше нет.
По сравнению с первым профилем invalid сократились с52 до4, но это не
исправило NLI/adequacy. Три ошибки mandatory validation — raw false с
высоким token score, а не срабатывание minimum0,90 на правильном raw true.
Score не является вероятностью истинности; снижать его минимум нельзя.

Generation16/16 citation-valid; claims/citations как структурированные значения
совпали с первым 14B профилем во всех16 случаях. Для неизменённых значений
переиспользована оценка разработчика:14pass/1fail/1unproven, не независимая
экспертная приёмка. Self-check принял duration/completion/quantity в первой
группе и actor во второй:3/8+1/8. Остальные ответы отклонены. Все4 принятых
входят в manual-pass группу, но полезность и общий semantic gate не пройдены.
Ошибочный reported и unproven address отвергнуты; их отказы не названы ошибкой.

Run502,00с, один process для обеих ролей, model_process_stopped=true.
Полные ответы/API traces остались неизменными в локальном каталоге
`var/ai/qualification/shared-ministral14b-canonical-v3`.
[Сводка](results/ministral14b-canonical-v3/summary.json) содержит все case IDs,
метки, решения, scores и ошибки без generated text/API-envelope;
[hash index](results/ministral14b-canonical-v3/raw-hashes.json) связывает её
с полными оригиналами. Владелец разрешил публикацию только сводок; полные API-отчёты
остаются локально. Эта ветка от develop не включает историю первоначальных
API-файлов из экспериментальной ветки. Исторические manifest hashes описывают
исходные измеренные checkout; новый кандидат получает отдельный manifest.

Вес8 239 593 024байта с прежним pinned SHA-256; inventory projection
9 905 137 203байта с data reserve250МБ сохранён. Это не новый installer/RAM
или voice proof. Production off, semantic_verified=false; src/version/main/
release assets и пользовательские данные не менялись. Runtime/source hashes
проверены до запросов; неизменный C# binary переиспользован после smoke.

Это второй неуспешный semantic corpus profile 14B. По правилу владельца
после двух попыток новые модельные итерации этого gate остановлены до
направления: другой кандидат в тех же10ГБ либо отдельно согласованный план
дообучения на другом синтетическом корпусе. Текущие49/49 и16/16 не становятся
training examples, не меняются и не заменяются более лёгкими проверками.
Новый независимый holdout, Q-AI-TEXT extraction, source corrections, реальные
HTTP/ASR/GUI/install/RAM/voice и раздельные90%/75% + architecture/E2E + CI/CD
остаются открыты. Следующий релиз не объявляется готовым.
