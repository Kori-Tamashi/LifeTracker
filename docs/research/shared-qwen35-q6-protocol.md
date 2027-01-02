# Qwen3.5-9B Q6_K: замороженное испытание и граница улучшения

Следующий артефакт после отклонённого Qwen3-14B IQ4_XS. Это другая версия
модели и более точная квантизация; результат прежнего Qwen3.5-9B Q4_K_M
не пересматривается. Изменение precision не гарантирует исправления NLI.
Владелец разрешил улучшение/дообучение близкого кандидата, сохранив строгие
критерии и10ГБ. API-отчёты остаются локально, публикуются только сводки.

## Артефакт

[Pinned GGUF](https://huggingface.co/bartowski/Qwen_Qwen3.5-9B-GGUF/tree/182be2fd6c7bc44887d88a91cb03ff009cc9f549),
Apache-2.0, revision `182be2fd6c7bc44887d88a91cb03ff009cc9f549`,
`Qwen_Qwen3.5-9B-Q6_K.gguf`,7 958 818 848байт, SHA-256
`073a9275e65d9c8cd2819cf5f77b99fbaa6e87ba591da6bbaa86ec073a64bfef`.
Используется только текстовый inference, без vision projector и внешнего API.
Один файл общих весов и один процесс для генерации и проверки.

[Inventory](results/shared-qwen35-q6/budget-v1.json): полный состав
9 624 363 027байт, запас375 636 973байта до десятичных10ГБ. Сохраняются
ASR/VAD, native BGE Q8, весь pinned llama b12870 runtime, Python framework/
stdlib, self-contained приложение, bridge, лицензии и250МБ данных.
Это проекция установленного пакета; RAM, новая упаковка и пик диска при
обновлении пока не квалифицированы. Старые исследовательские модели не
поставляются одновременно с выбранной моделью.

## Неизменные критерии

[Manifest](../../tools/qualification/journal-retrieval/shared-qwen35-q6-v1.json)
фиксирует модель/runtime/входные hashes до первого model request.
ctx4096,parallel1,threads4,ngl99,reasoning off/budget0,temp0,seed42,
verifier1024/generation512. Canonical-evidence/evidence-first schema,
prompts и parser сохраняются: только исходные source IDs/quotes, без gold
или выведенных ролей, свободный supported boolean. Native pre-sampling
verdict logprobs обязательны, score≥0,90; score не вероятность истинности.

Сначала3/3 operability valid/correct, иначе corpus не запускается.
Затем обязательные17/17+32/32 entailment и16/16 adequacy, все регрессии
26/26+12/12+28/28+14/14 и обе группы8+8 генерации с claim/answer checks.
Любая ошибка/пропуск/invalid/false accept/false reject даёт AND=false;
semantic провал не отменяет оставшиеся объявленные задачи анализа.
Один запрос на случай, без retries, редактирования или перегенерации.
Все16 генераций требуют review, включая отказанные self-check.
Все145 labeled inputs известны и считаются regression, не blind holdout.

Полный успех здесь только допускает новое независимое испытание; он не
закрывает Q-AI-TEXT extraction, source corrections, retrieval/HTTP/ASR/GUI/
install/RAM/voice, unit90%/integration75% по модулям, architecture/E2E и CI/CD.
Production off,semantic_verified=false; версия/main/assets не меняются.

## Когда допускается отдельное улучшение

До просмотра ответов близость для исследовательского решения определена так:
145/145 valid, ни одного false acceptance на corpus, не менее143/145 correct,
не менее48/49 обязательных entailment и15/16 adequacy, citation-valid16/16
и developer review16/16 claims/adequacy. Это НЕ снижение критериев приёмки:
даже один оставшийся неверный ответ означает reject, релиз запрещён.

Только при выполнении этой границы допускается один отдельно зарегистрированный
эксперимент улучшения формата/декодирования либо локального дообучения.
Дообучение потребует нового синтетического train/dev с разделением по
сюжетам/шаблонам/лексике и отдельного независимого holdout до обучения.
Прежние145 контрольных примеров, labels, ошибки и близкие перефразировки
не используются как training examples. Существующие labels не исправляются
под модель; каждый артефакт/adapter и объединённые веса получает новый hash.
Доставка вместе с adapter/runtime/tokenizer обязана остаться≤10ГБ.
Инструменты, длительность и ресурсы обучения фиксируются отдельным протоколом
после проверки доступного локального стека; обучение сейчас не начинается.

Если граница близости не выполнена, этот профиль отклоняется без подстройки
на контрольных ответах. Это ограничивает число попыток и сохраняет смысл
независимой проверки. Полные ответы пишутся только в новый локальный каталог
`var/ai/qualification/shared-qwen35-9b-q6-v1`; публично — case IDs, scores,
решения, метрики и хеши оригиналов, без generated text/API/token traces.
