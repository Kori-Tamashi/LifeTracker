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
