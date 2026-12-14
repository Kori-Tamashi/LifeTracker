# Модельная оценка owner binding v3

План фиксируется до inference. Один локальный исследовательский прогон 17 semantic
cases: девять grounded identity v2 regression cases и восемь owner-binding
contrasts. Это пересекающиеся developer examples, не 17 независимых измерений
качества и не holdout. Старые fixtures/prompts/reports не переписываются.

## Явная версия запроса и отсутствие oracle metadata

Contract v3 / metric v2 добавляет owner_binding в каждый claim: mode и source refs.
Schema и independent normalizer требуют owner с first_person/self_identification
и непустым proposed evidence; other/not_owner и unknown/unresolved имеют пустые
binding refs. Semantic verification не выполняется наличием source ref: все
binding assertions semantic_verified=false и требуют review. Нельзя прислать
verified-флаг или автоматическое разрешение записи/награды.

Ранее request_id повторял описательный case ID, например категорию named-other.
Это потенциальная подсказка о сценарии, даже без expected labels. V3 использует
непрозрачный deterministic fence из SHA-256(id/revision/text); case ID остаётся
только в локальном отчёте. System/user payload не содержит rationale, gold claims,
правильные aliases или binding annotations. V1/v2 payload behavior сохранено для
воспроизведения; старые измерения не переоцениваются и не выдаются за отсутствие
этого ограничения. Новый прогон меняет и контракт, и fence — причинное улучшение
только от одного поля owner_binding из него выводить нельзя.

`owner-binding-model-development.json` объединяет прежние тексты без исправления
их labels. Binding-разметка добавлена отдельно до запросов: для retelling owner
источник авторской связи сохраняется из первой строки, для отдельных эпизодов —
из соответствующей строки; именованные другие люди не получают owner proof.
Файлы исходных v1/v2/contrast наборов остаются неизменными.

## Раздельные сигналы

Labels TP/FP/FN, structural relations exact и anchored exact сохраняются. Новый
binding_exact сравнивает mode и непробельный source coverage основания, объединяя
raw proofs одного явного person/episode occurrence; номера aliases и объединение
пересказа не создают ошибку сами по себе. Этот показатель не заменяет anchored
оценку самого действия и semantic review смысла основания.

Unsupported owner labels и conservative unknown считаются отдельно. Невалидные
outputs не интерпретируются как надёжные owner claims; их число публикуется как
invalid_owner_outputs_unscored. Ноль owner ошибок при invalid output не означает
безопасность или успех. Все false/missing/unknown результаты остаются в отчёте.

До запуска критерий полного development-прохождения: valid17/17, relations17/17,
anchored17/17, binding17/17, unsupported owner labels0, invalid outputs0.
Даже это не допуск ИИ: независимый 60-case corpus, речь/retrieval, ресурсы и прочие
Q-AI-TEXT gates остаются обязательными.

Параметры: проверенные 9B Q4_K_M и llama.cpp b12870, M5 Pro/24 GiB/macOS 26.7.3,
loopback/offline, context4096/parallel1/threads4/GPU99, reasoning off,
temperature0/seed42/max_tokens1024. Один запрос на случай, без repair/retry и
настройки после ответов; warmed model/prefix cache разрешён. Все request/prompt/
corpus/report hashes и каждый output сохраняются, report files не перезаписываются.
