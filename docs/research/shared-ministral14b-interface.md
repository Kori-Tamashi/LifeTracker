# 14B: operability и одна транспортная поправка

Исходный [протокол](shared-ministral14b-protocol.md) опубликован до inference
в `c100f6bc2382785bab4f35eb6665fe84eb68ac8d` (локальный `b286f2c`).
Вес 8 239 593 024 байта и pinned SHA-256 подтвердились при завершении уже
существовавшей загрузки; параллельного скачивания или замены моделей не было.

## Первый preflight: схема не пройдена

[Run](results/shared-ministral14b/initial-run.json) и
[полный operability](results/shared-ministral14b/initial-operability.json)
сохранены побайтно. Raw verdicts true/false/false правильны, но valid/correct
только 1/3: во втором и третьем ответе evidence объекты содержат лишние поля
subject/episode_id. Строгий parser их отверг, как и должен. Первый positive
вердикт имел score 0,99170 и прошёл прежний floor. Корпусные 145 решений,
генерация и verification **не запускались**: их качество пока неизвестно,
это не результат 0/145. Свой model process остановлен.

## Предрегистрация transport v2 до первого corpus request

Одна поправка явно включает `--evidence-schema` только для verifier в новом
[manifest v2](../../tools/qualification/journal-retrieval/shared-ministral14b-schema-v2.json).
[API b12870](https://github.com/ggml-org/llama.cpp/blob/b12870/tools/server/README.md)
поддерживает response_format=json_schema, включая OpenAI wrapper strict=true.
Схема требует прежние четыре поля в прежнем порядке evidence,
unsupported_parts, question_gap, supported; evidence item содержит только
source_id/quote, additionalProperties=false. Типы — string arrays/enum/boolean.
Веса, sampler, semantic prompts, labels, min score 0,90, 49/49 и 16/16,
все 145 corpus cases, 16 generation questions и assistant_voice неизменны.

Это ограничение структуры вывода, не ослабление parser: он по-прежнему
самостоятельно сверяет полные цитаты, ID, буквальные неподтверждённые части,
атрибуцию/контекст через модельный gate и согласованность verdict. Schema
не подставляет gold labels и не фиксирует supported, не доказывает поддержку
утверждения. Unit transport test подтверждает: даже при включённом флаге
сохранённый модельный ответ с subject/episode_id по-прежнему отвергается.

Порядок properties заранее проверен по pinned исходникам:
[common_json](https://github.com/ggml-org/llama.cpp/blob/b12870/common/json.h)
сохраняет insertion order, а
[converter](https://github.com/ggml-org/llama.cpp/blob/b12870/common/json-schema-to-grammar.cpp)
строит required properties последовательно. Ключ supported остаётся последним.
Семантические проверки и probability_guard не менялись. API по-прежнему
запрашивается с post_sampling_probs=false; parser принимает только logprob,
а не post-sampling prob. Grammar меняет процесс формирования ответа, поэтому
score не сопоставляется напрямую с исходным json_object режимом и тем более
не называется вероятностью истинности. Никакой ручной renormalization нет.

Новый источник/схема/все входы коммитятся до повторного preflight; вывод идёт
в новый shared-ministral14b-schema-v2, исходные артефакты не заменяются.
Сначала прежние три out-of-corpus operability пары, затем, только при 3/3,
вся замороженная матрица без повторного семплирования. Это одна попытка
исправить формат до semantic trial; при повторном operability сбое дальнейшие
исправления этой ошибки останавливаются по правилу двух неуспешных попыток.
Production/версия/main/assets и пользовательские данные не меняются.
