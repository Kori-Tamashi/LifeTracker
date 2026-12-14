# Grounded identity v2: зафиксированный прогон

14 декабря 2026 года выполнен один development-прогон по
[правилам v2](grounded-identity-v2.md). Результат **unqualified**:
valid9/9, relations exact7/9, anchored exact6/9; критерий полного прохождения
9/9 по всем трём показателям не выполнен. Это не переоценка старого v1 output
и не независимый holdout. Capabilities, production extractor и релиз не включались.

## Воспроизводимость

Исходный commit `861f633b8e3236ee593cc42876b4b1f721dc9f99` прошёл полный CI
после интеграции правил. До запросов сохранён план
`var/ai/qualification/grounded-v2-20261214/plan.json`, SHA-256
`e9aae385170cbcf2f4eea79250d0ef8887a568b8a602d96e92852620655b5b24`.
Raw `run1.json` сохранён там же, SHA-256
`c35fbd7c89eb4fe604e38e96983af87e759454fa5341a1bf12f6a250c69ed04a`;
[полный synthetic report](grounded-v2-results.json) содержит каждый output,
request hashes и case metrics.

Corpus SHA-256 `888cfa95c50515a02bdaa5635e41cec31fa1b0ce7ad96162f7ee4bf51d693d92`;
base prompt SHA-256 `1241b8223168c7a2f4d15066972638e3b915c560320bd72613384b6aa0108fba`.
Contract version v2, metric version v2, semantic schema grounded-proposal-v2.
Параметры неизменны: ранее проверенные 9B Q4_K_M и llama.cpp b12870,
M5 Pro/24 GiB/macOS 26.7.3, offline loopback, context4096/parallel1/threads4/GPU99,
reasoning budget0 / enable_thinking false, temperature0/seed42/max_tokens1024.
Model SHA-256 `d784ce9eda1a5a7b51e8f705a9e6310844bf4f173654d115823c775fdea56d43`.
Модель заранее загружена; prefix cache разрешён. Без repair/retry и настройки по
ответам. Личные данные не использовались; собственный runtime остановлен.

## Измерения и конкретные отклонения

| Показатель | Результат |
| --- | --- |
| Смысловые cases / offline reject fixtures | 9 / 4 |
| Valid | 9/9 |
| Labels TP / FP / FN | 12 / 2 / 2 |
| Structural relations exact | 7/9 |
| Anchored exact | 6/9 |
| Cases с unresolved identity | 3 |

Суммы case metrics независимо сверены с агрегатами. Отдельно приведены labels,
структура связей и evidence anchors; правильная cardinality не объявляется
правильным разрешением identity. V1 scores сохраняются в собственном отчёте;
изменение версии правил и набора не даёт прямого числового сравнения качества.

- id03: два эпизода сохранены, но для каждого выбран полный source вместе с
  собственной строкой. Relations exact выполнен, anchored exact нет: основания
  каждого эпизода включают также текст другого действия.
- id07: polarity negated и modality intention сохранены, episode_ref=null вместо
  эталонного alias. Structural exact не выполнен по зафиксированной конвенции.
  Это консервативная unresolved связь, не ложное совершённое действие и не
  разрешение на награду; unknown нельзя скрывать или автоматически повышать.
- id13: четыре claims сохранены, но прогулка и тренировка Ивана отнесены к owner,
  а действия Петра — к other. Исходник содержит именованных людей в третьем лице,
  не связывает Ивана с автором. Без явного основания это неподдержанное повышение
  third-person identity до владельца. Одновременно выбран широкий full source.

Остальные шесть случаев совпали по anchored v2, включая unknown person/episode,
пересказ, двух других людей, отрицание и простой факт. Все normalized proposals
по-прежнему требуют review; транспортная валидность не доказывает истинность.

## Следующий законченный срез

Текущий кандидат не допущен; новая замороженная выборка пока не расходуется.
Приоритетный пробел — явное основание связи именованного лица с владельцем.
Следующий исследовательский срез должен формализовать owner binding и проверить
контрастные случаи: имя другого человека, явное самоотождествление, неизвестная
связь и ошибочное owner-повышение. Не предоставлять модели правильный ответ в
метаданных, не угадывать владельца по имени, не вводить keyword-only решение.
Отделить консервативный unknown от ложного owner действия в отчётах, сохранив
зафиксированный exact criterion и все ошибки. После проверки контракта — новый
ограниченный опыт, а не бесконечная prompt-only подгонка этого набора.
Полный Q-AI-TEXT, независимый corpus, речь/retrieval и ресурсные gates остаются открытыми.
