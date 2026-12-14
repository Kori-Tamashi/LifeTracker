# Оценка grounded identity — 14 декабря 2026 года

План фиксируется до inference. Один локальный исследовательский прогон нового
контракта на восьми смысловых identity-development cases. Четыре reject fixtures
остаются проверками валидации, а не модельными примерами с некорректным эталоном.
Это не holdout, не новый Q-AI-TEXT gate и не сравнимый процент со старым tuple probe.

`grounded_extraction_metrics.py` считает labels TP/FP/FN после нормализации,
отдельно exact структурного графа person/episode relations и exact того же графа
с coverage исходных UTF-16 evidence spans. Канонизация перебирает порядок вершин:
номера локальных aliases и порядок claims не важны, связи same/different/unknown
важны. Unknown не совпадает с resolved. Owner/subject/modality/polarity входят
в цвет вершины. Structural exact не доказывает правильность текстовой личности.

Anchored exact дополнительно требует того же объединённого coverage источника.
Перекрывающиеся фрагменты объединяются; ссылка на весь текст не получает точного
совпадения вместо размеченной строки. Это строгая development-конвенция, а не
мера смысла цитаты: более широкий, но содержательно уместный excerpt может не
совпасть. Оба показателя публикуются, без скрытого выбора выгодного.

Exact graph ограничен шестью нормализованными claims (до 720 перестановок).
Более длинный ответ получает graph_comparable=false и exact=false; все его label
FP/FN остаются в отчёте. Ничего не обрезается ради зелёной оценки. Это предел
диагностического алгоритма, не разрешение приложению терять claims.

`probe_grounded_extraction.py` принимает только literal loopback endpoint,
отключает proxies/redirects, независимо проверяет JSON Schema и normalize.
Expected claims используются только после построения request; в network payload
их нет. Failed output остаётся failed и FN; diagnostics ограничены 8192 символами.
Существующие report files не перезаписываются. Любой report qualified=false.

Параметры опыта: ранее проверенные 9B Q4_K_M и llama.cpp b12870, M5 Pro/24 GiB,
context4096, parallel1, threads4, GPU layers99, offline, reasoning budget0 /
enable_thinking false, temperature0, seed42, max_tokens1024. Один запрос на случай,
без repair/retry и настройки по ответам; prefix cache разрешён, модель прогрета.
Фиксируются request/corpus/prompt/report hashes и каждый invalid/unknown результат.
Полного прохождения development-набора можно заявить только при 8/8 valid,
8/8 relations exact и 8/8 anchored exact; это всё равно не допуск ИИ.

## Результат и ограничения эталона

Прогон выполнен один раз, без изменения prompt/schema/разметки. Собственный runtime
остановлен. Исходный локальный commit до inference `a7969bb`, SHA-256 исходного
плана `0a83cc5ccf23f48e0676f7dc211b0705dcf4dec703b15f5afea0f7106f6049c4`.
Raw report `var/ai/qualification/grounded-identity-20261214/run1.json`, SHA-256
`aa58245ae5d2adaad6e0372f96a6cfa7e12380cc02295e5a587490db353f3d92`;
[все результаты и ограниченная диагностика](grounded-identity-results.json) сохранены.
Corpus SHA-256 `314da9938deb103fc2d4ed2c624670896742b059e966babf147149917923702f`;
base prompt SHA-256 `182de98c3138f0f1b346cbee7cd84cd4c83f1cd0e01d2819dd547f8b4322287e`.
Каждый фактический request имеет отдельный SHA-256 в отчёте. Model SHA-256
`d784ce9eda1a5a7b51e8f705a9e6310844bf4f173654d115823c775fdea56d43`;
параметры соответствуют плану. Новых моделей/сетевых сервисов не подключали.

| Показатель по исходной development-разметке | Результат |
| --- | --- |
| Смысловые cases / reject fixtures | 8 / 4 (reject проверяются offline) |
| Valid | 8/8 |
| Labels TP / FP / FN после normalize | 8 / 2 / 2 |
| Structural relations exact | 5/8 |
| Anchored exact | 3/8 |
| Ответы с unresolved identity | 2 |

Это сырые показатели исходного эталона, не качество личности/модели на независимом
корпусе. Полного прохождения development-критериев нет. Положительный результат:
все восемь ответов прошли fence/schema/normalize; модель не генерирует quotes,
а сохранённые цитаты получены host из источника. Структурно сохранены пересказ
одного эпизода и два отдельных собственных эпизода. Семантический допуск из этого
не следует; все предложения требуют review.

`id05/id06`: модель выбрала uncertain вместо affirmed, хотя неизвестность относится
к личности или связи эпизода, а не к факту упомянутой прогулки. Для id05 эталон
также требует episode_ref=null при неизвестном лице, а output задаёт episode-1;
из самого текста не следует, что неизвестный человек исключает известный эпизод.
Эта дополнительная конвенция эталона требует пересмотра, не скрытого повышения
метрики после просмотра ответа.

`id04`: два человека сохранены, но output использует два episode refs; эталон
задаёт общий episode-1. Текст «каждый отдельно» и текущий контракт недостаточно
обосновывают общий ID. Не считать это доказанным объединением людей моделью:
проблема в незафиксированном scope episode alias между субъектами.

`id02`: structural exact пройден; anchored exact не пройден, потому что ссылка
на весь текст включает перевод строки, отсутствующий в объединении двух эталонных
line spans. Это артефакт строгого coverage, не доказанная ложная интерпретация.
`id03`: для каждого из двух эпизодов также выбран полный source, поэтому основание
шире отдельной размеченной строки; это отдельный вопрос точности выбора evidence.
Исходные scores и corpus сохранены без исправлений задним числом.

Следующий законченный срез — уточнить и проверить независимые состояния person,
episode и occurrence certainty, scope episode alias и политику evidence coverage;
версионировать development-разметку/метрики с явным описанием изменений. Добавить
negative cases одинаковой cardinality, но неверной привязки к текстовому человеку.
Только затем повторять model evaluation; не настраивать модель на спорные оценки.
Новый holdout, production extractor и полный Q-AI-TEXT остаются закрытыми.
