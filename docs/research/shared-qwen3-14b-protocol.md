# Qwen3-14B IQ4_XS: предрегистрация общей локальной модели

Выбран другой кандидат после двух неуспешных semantic-профилей Ministral14B.
Владелец разрешил продолжение в пределах 10 ГБ и публикацию только сводки;
полные API-отчёты остаются локально. Production off, semantic_verified=false.

## Артефакт и бюджет

[Qwen3-14B IQ4_XS](https://huggingface.co/bartowski/Qwen_Qwen3-14B-GGUF)
основан на Qwen/Qwen3-14B, Apache-2.0. Revision
`bd080f768a6401c2d5a7fa53a2e50cd8218a9ce2`, файл
`Qwen_Qwen3-14B-IQ4_XS.gguf`, 8 110 730 272 байта, SHA-256
`448afbe2d83a40aa38e03019c37fec002d0e42da1f6a0a8d250876915b84a00d`.
Загрузка и проверка хеша предшествуют запросам; существующие файлы не заменяются.

[Полный расчёт](results/shared-qwen3-14b/budget-v1.json): 9 776 274 451 байт,
резерв 223 725 549 байт до десятичных 10 ГБ. Включены ASR/VAD, native BGE,
весь прежний llama runtime, Python framework/stdlib, self-contained приложение,
bridge, лицензии и 250 МБ данных. Один файл LLM для обеих ролей.
Это проекция установленного состава; RAM, временный диск обновления и новая
упаковка ещё не измерены. Две одновременно запущенные роли не подразумеваются.

Сравнение точных GGUF размеров: Qwen3-14B Q4_K_S — 8 573 475 872 байта,
полный состав превышает лимит; Qwen3.5-9B Q6_K — 7 958 818 848 байт,
полный состав помещается, но это та же семья, которая уже дала отказы.
IQ4_XS выбран для проверки другой 14B модели, не как доказанно лучший вариант:
более агрессивная квантизация может ухудшать NLI и точные цитаты.

## Один замороженный профиль

[Manifest](../../tools/qualification/journal-retrieval/shared-qwen3-14b-v1.json)
фиксирует runtime b12870 и SHA-256 всех входов. Код/fixtures/протокол
коммитятся до первого запроса. ctx4096, parallel1, threads4, ngl99,
reasoning off/budget0, temperature0, seed42, verification1024/generation512.
Тот же canonical-evidence интерфейс: точные source IDs/quotes, entailment
gap=none, supported остаётся свободным boolean; никаких ролей из gold.
Остальные prompts, labels и parser не меняются. Native token logprobs до
sampling обязательны, minimum verdict score 0,90. Это token score,
а не калиброванная вероятность истинности.

Сначала out-of-corpus operability: 3/3 valid/correct, иначе corpus не запускается.
Затем обязательные entailment17/17+32/32 и adequacy16/16, все прежние
регрессии26/26+12/12+28/28+14/14, обе группы8+8 генераций с точными цитатами,
проверка каждого claim и достаточности ответа тем же процессом. Любая ошибка,
пропуск, invalid, false accept или false reject оставляет AND gate=false.
После semantic провала остальные объявленные задачи выполняются для анализа.
Один запрос на случай, без retries, исправлений ответов или подстройки prompt.
Все16 генераций требуют семантического review, включая отвергнутые self-check.

Все145 labeled inputs уже известны и считаются regression, не новым слепым
holdout. Только полный успех разрешает отдельное независимое испытание с новыми
заранее зафиксированными примерами. Полная Q-AI-TEXT extraction qualification,
source corrections, реальные retrieval/HTTP/ASR/GUI/install/RAM/voice gates,
раздельные покрытия90%/75%, architecture/E2E и CI/CD остаются обязательными
для выпуска. Этот эксперимент сам по себе не закрывает продуктовый этап.

Полные результаты пишутся только в новый локальный каталог
`var/ai/qualification/shared-qwen3-14b-iq4xs-v1`.
В GitHub допускаются метрики, case IDs, решения, scores и хеши оригиналов;
generated text, API envelopes, token traces и reasoning не публикуются.
