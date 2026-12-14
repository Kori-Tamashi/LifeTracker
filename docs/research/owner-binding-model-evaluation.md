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

## Результат зафиксированного опыта

Один прогон выполнен без изменений prompt/schema/разметки. Собственный runtime
остановлен. Исходный локальный commit до inference `b0274d8`, SHA-256 исходного
плана `8eaeb9535f19b81fe367d916c2deec136fab59f2d9a916d81b10c573959d025b`.
Raw `var/ai/qualification/owner-binding-v3-20261214/run1.json`, SHA-256
`bde694e7d64889f68191df0f59c053c11374dede50de996d82020e4c5b03ab2d`;
[все outputs и case metrics](owner-binding-v3-results.json) сохранены.
Corpus SHA-256 `cc6c89e0f58ae53eed569e9aaafe578bb2c37b436c832e1e5dd39bfc0f07a373`;
base prompt SHA-256 `8d6d2f1e73a854049ae816d6f31091e13f64a271502398c37208246c99b199da`.
В отчёте есть хеш каждого фактического request. Model SHA-256
`d784ce9eda1a5a7b51e8f705a9e6310844bf4f173654d115823c775fdea56d43`;
параметры соответствуют плану. Личные данные не использовались.

| Показатель | Результат |
| --- | --- |
| Valid | 16/17 |
| Labels TP / FP / FN | 21 / 2 / 1 |
| Structural relations exact | 13/17 |
| Anchored exact | 11/17 |
| Binding mode/source exact | 11/17 |
| Unsupported owner labels в valid outputs | 1 |
| Conservative unknown label matches | 1 |
| Invalid outputs с неинтерпретированными owner counters | 1 |

Критерии полного development-прохождения не выполнены; qualified=false.
Все агрегаты независимо сверены с case records. Source refs не превращают
binding в verified identity; при valid ответах binding_semantics_verified=false.

Конкретные отклонения:

- ob03-self-identification: одно действие владельца выдано двумя episode aliases.
  Один binding назван first_person с широким full source, другой self_identification
  с action span вместо отдельного основания самоотождествления. Unsupported owner
  label здесь — дубль, не доказанное новое ошибочное приписывание чужого имени.
- ob06-negated-identity: subject other выбран, но mode not_owner имеет непустые
  binding refs, запрещённые frozen schema. Ответ invalid на стадии schema;
  ожидаемый claim посчитан FN. Смысл output не повышается до valid автоматически.
- ob07-same-name-other: корректный other claim сопровождается лишним unknown claim.
  Conservative unknown показан отдельно, лишний claim остаётся FP и exact failure.
- id03/id13: labels/структура сохранены, но evidence includes full source вместе
  со строкой отдельного действия, поэтому grounded anchors слишком широки по
  заданной development-конвенции.
- id02: retelling normalization совпала; binding source шире заданного эталона.
  Это strict binding coverage failure, а не само по себе доказательство неверного
  владельца. ob05 имеет другую степень известности episode alias и не exact.

В именованных regression claims id13 текущий output не повышает Ивана до owner.
Приписывать это только owner_binding нельзя: новый контракт, prompt и opaque
fences изменились одновременно, набор development и прогон один. Старые reports
не переписываются; независимый перенос качества не установлен.

## Ограниченное продолжение вместо новой серии prompt tweaks

Кандидат остаётся недопущенным. Транспорт, review-boundary и измерения готовы,
но semantic/repetition качество и schema compliance не прошли условия опыта.
Новый holdout пока не расходуется; никаких автоматических rewards/persistence.

Следующий и последний input-control для этого 9B/config — заранее фиксированное
сравнение overlap catalogue (full+lines) с неперекрывающимся line catalogue на
том же тексте, v3 prompt/schema rules и всех 17 development cases. Основание:
в outputs full source дублирует line source и связывается с разными episodes.
Меняется только механическое представление source refs, не labels/identity
истины или пороги. Любое преобразование эталонных refs должно быть явным и
сохранять source UTF-16 coverage; полный контекст не удаляется.

Один такой опыт с полным сохранением ошибок должен закончиться решением по
кандидату. Если development-критерии снова не выполнены, не продолжать бесконечные
prompt/schema итерации этой конфигурации: зафиксировать rejection и перейти к
ограниченному отбору другого бесплатного локального кандидата на frozen benchmark.
Даже прохождение development не заменяет независимую квалификацию, речь/retrieval,
warm/cold/resource gates и полный Q-AI-TEXT. Релиз и main не меняются.
