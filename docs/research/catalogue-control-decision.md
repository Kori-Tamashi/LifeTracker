# Решение по Qwen3.5-9B / v3 extraction config

15 декабря 2026 года. **Конфигурация отклонена для текущего извлечения.**
Последний [заранее зафиксированный input-control](catalogue-input-control.md)
завершён: ни один arm не выполнил полный development gate. Новых prompt/schema/
input итераций этой конфигурации не планируется. Это завершение её исследования,
не завершение Q-AI-TEXT, R1/R2 или выпуск продукта. `qualified=false`.

## Измерения

| Метрика | Overlap | Lossless lines | Требуется |
| --- | --- | --- | --- |
| Valid | 16/17 | 16/17 | 17/17 |
| Relations exact | 13/17 | 12/17 | 17/17 |
| Anchored exact | 11/17 | 12/17 | 17/17 |
| Binding exact | 11/17 | 12/17 | 17/17 |
| TP / FP / FN | 21 / 2 / 1 | 21 / 3 / 1 | Exact gates выше |
| Unsupported owner labels | 1 | 2 | 0 |
| Invalid, owner output unscored | 1 | 1 | 0 |

Raw reports сохранены полностью: [overlap](catalogue-control-overlap-results.json),
[lines](catalogue-control-lines-results.json), включая request hashes, все ответы
и ошибки. SHA-256 соответственно:
`e50f4a9043ed25e9664da73c4e9b72d9ed4ef5781ba756b8261143f6efc8ee93`,
`db8c5d2f0c0972746b448989553313ba043393fafe36db9133fb1a94408c37bd`.
Предыдущий [v3 report](owner-binding-v3-results.json) не заменён и не пересчитан.

Сверены все 17 overlap request hashes с прежним v3: совпадают. Между arms
11 запросов буквально одинаковы; меняются только шесть многострочных cases:
id02, id03, id13, ob03, ob06, ob07. Prompt hash одинаков:
`8d6d2f1e73a854049ae816d6f31091e13f64a271502398c37208246c99b199da`.
Gold refs переведены механически с точным сохранением non-whitespace coverage,
labels/modes не менялись; gold не передаётся модели. Context сохранён losslessly.

В lines устранены прежние exact mismatches id03/id13, но id02 теперь содержит
лишний owner event. Ob03 сохраняет лишний owner event; ob06 добавляет unknown
claim; ob07 нарушает schema. В overlap schema-invalid был ob06. Все invalid
остаются FN, отсутствующий owner score не считается нулём. Owner counters здесь
включают дубликаты верного owner (id02/ob03), поэтому не доказывают приписывание
чужого действия владельцу. Binding exact отдельно от action anchors.

## Ограничения и следующий результат

Ob05 имеет неоднозначный эталон: неизвестный автор записки сочетается с
episode_ref=null, хотя v2 допускает локальный episode при неизвестном person.
Модель выбирает episode-1; это нельзя уверенно назвать семантической ошибкой.
Эталон и scores после измерения не исправлялись. Остальные независимые провалы
не позволяют принять config даже при исключении ob05. Exact coverage mismatch
также не всегда означает выдуманное действие. Один нерандомизированный запуск
на использованном development corpus не доказывает устойчивость, причинность
или ускорение; latency arms не сравнивается. Независимый holdout не расходован.

Следующий законченный шаг: ограниченный документированный отбор другого
бесплатного локального кандидата для имеющихся M5 Pro / 24 GiB. До сравнения
кандидатов — desk review неоднозначности ob05 с отдельной версией разметки и
сохранением этих исходных scores. Зафиксировать кандидата, доступность/лицензию,
ресурсный бюджет и критерии до новых запросов; не возвращаться к настройке
отклонённого 9B/config. Если подходящего бесплатного кандидата нет, явно
зафиксировать блокер. Production extractor не подключён; semantic_verified=false
и обязательный review сохраняются, все полные Q-AI-TEXT gates остаются открытыми.

## Проверка воспроизводимости

Frozen protocol local commit `6b0998e` создан до inference; SHA-256 его документа:
`a3ba8e6761241610d6c64615b0c411f701c66d35619e2e87a75a2528e128eb53`.
Model/archive hashes повторно проверены, все 43 runtime files совпали с архивом.
Параметры, окружение и запрет retry — в протоколе. Выполнены ровно 34 запроса,
оба отчёта завершены; loopback runtime остановлен после измерений.
164 tooling tests, Ruff check/format, project check и diff whitespace прошли.
Продуктовый src, профили, production thresholds и release assets не изменены.
Полный PR CI требуется отдельно перед merge.
