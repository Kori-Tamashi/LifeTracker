# Последний input-control 9B/config — 15 декабря 2026 года

План фиксируется до запросов. Это последний опыт по текущему Qwen3.5-9B Q4_K_M /
v3-owner-binding config. Два новых прогона всех 17 development cases в фиксированном
порядке overlap → lines. Меняется только механический source catalogue; prompt,
schema rules, исходные тексты, labels, identity/binding modes, параметры и критерии
сохраняются. Старые результаты не заменяются.

## Представление и эталонные refs

Overlap сохраняет прежние full+line sources. Lines делит весь исходник на
неперекрывающиеся части по непустым физическим строкам. Начальные/промежуточные/
конечные пробелы и CR/LF включаются в соседнюю часть. Concatenation всех parts
буквально равна исходнику; ни отрицания, ни инструкции, ни имена не удаляются.
Каждая часть содержит непробельный текст и имеет точные UTF-16 границы.

`source_catalogue_control.py` переводит action/binding refs эталона в новые refs
механически. Labels, person/episode aliases и modes не меняются. Непробельные
UTF-16 позиции coverage обязаны совпасть точно; неподходящий partial reference
отвергается, а не расширяется. Raw whitespace coverage может измениться, поскольку
перевод строки теперь входит в часть; это явно соответствует прежним v2 метрикам,
не новой уступке scoring. Все символы исходного контекста сохранены losslessly.

Преобразованный эталон остаётся только у evaluator, в request его нет. Каждый
case имеет expected_mapping_sha256 для аудита. Оpaque fences одинаковы в arms.
Schema ref enum адаптируется к механическим IDs каталога, остальные правила те же.
Default overlap и v1/v2/v3 поведение без нового аргумента сохраняются.

## Условия и конечное решение

Проверенные model SHA-256
`d784ce9eda1a5a7b51e8f705a9e6310844bf4f173654d115823c775fdea56d43`,
llama.cpp b12870 / archive
`1851d7467a18c632bf720b7c99b2d32f181c51be6210e33e03ed6db8e8063660`.
Перед опытом хеши повторно сверяются, извлечённые runtime files сравниваются
с архивом. M5 Pro/24 GiB, offline loopback, context4096/parallel1/threads4/GPU99,
reasoning off, temperature0/seed42/max_tokens1024. Один запрос на case в каждом
arm, без repair/retry, перезаписи reports или настройки после ответов. Model warm,
prefix cache разрешён. Один нерандомизированный опыт не доказывает причинность
или устойчивость; latency arms не сравнивается как ускорение.

Для полного development-прохождения arm требует valid17/17, relations17/17,
anchored17/17, binding17/17, unsupported owner labels0 и invalid0. Ни один критерий
не удаляется. Если ни один arm не проходит, текущий 9B/config отклоняется для
этого извлечения: новых prompt/schema/input итераций не будет. Следующий шаг —
ограниченный отбор другого бесплатного локального кандидата на frozen benchmark.
Если arm проходит, это только основание для независимой широкой квалификации;
ИИ всё ещё не включается в приложение. Полный Q-AI-TEXT и release gates сохраняются.
