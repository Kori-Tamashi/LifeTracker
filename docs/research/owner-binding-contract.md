# Исследовательский owner-binding контракт

Срез отвечает на неподдержанное owner-повышение в
[grounded v2 прогоне](grounded-v2-run.md). `tools/extraction_owner_binding.py`
расширяет исследовательский envelope предложением основания, но не распознаёт
личность по ключевым словам и не делает semantic authorization. Ни src, ни
хранение, ни существующий OwnerActionPolicy не меняются.

## Явное основание без автоматического доверия

Каждый raw claim имеет дополнительный owner_binding с mode и evidence_refs:

| Subject | Допустимый mode | Binding refs |
| --- | --- | --- |
| owner | first_person / self_identification | Непустые refs текущего source catalogue |
| other | not_owner | Пустые |
| unknown | unresolved | Пустые |

Bare owner, owner+unresolved, неизвестные/repeated refs и произвольные поля вроде
semantic_verified=true отвергаются. После проверки обычный grounding normalizer
по-прежнему проверяет envelope fence, labels, action evidence и identity aliases.
BindingAssertion получает claim_index от host по порядку raw output, не от модели.
OwnerBindingBatch сохраняет исходный SourceContext и все binding assertions,
даже если retelling normalization объединила несколько claims в один proposal.
Индексы относятся к raw claims до объединения; подтверждать их по индексам
нормализованного списка нельзя.

Все assertions имеют semantic_verified=false и review_required=true; proposals
тоже требуют review. Само наличие first_person или ссылки на source не доказывает,
что речь принадлежит автору: «я» может быть репликой соседа или отрицанием связи.
Структурно допустимое ложное основание не становится проверенной identity.
Это явно проверено негативными тестами, а не скрыто за словом grounding.

Контракт не предоставляет модели профиль/настоящее имя владельца, глобальные ID,
готовую правильную классификацию или разрешение записи/награды. Semantic review
и Q-AI-TEXT остаются отдельными обязательными условиями. Пока это не подключено
к model request/production adapter; согласование нового wire schema — следующий шаг.

## Контрастные development cases

`tests/fixtures/ai/owner-binding-development.json` содержит восемь synthetic случаев:
авторское я, именованное третье лицо, явное самоотождествление, цитата соседа,
неизвестный автор старой записи, отрицательное самоотождествление, другой человек
с тем же именем и неизвестная связь с эпизодом. Эталонные mode/refs находятся
только в development-разметке. Модели эти случаи в этом срезе не отправлялись.

Тесты намеренно подают structurally valid owner+first_person для третьего лица
и цитаты с «я». Такой payload требует review и остаётся semantic_verified=false;
он не объявляется семантически отклонённым самим normalizer. Это ограничение
прототипа: он проверяет ссылки и противоречия структуры, а не смысл русского текста.
Догадка по наличию имени, «я» или «мой» не добавлена.

## Раздельные диагностические счётчики

owner_dispositions сравнивает label-level action/polarity/modality после обычной
нормализации. unsupported_owner_labels считает избыток owner labels относительно
эталона; unresolved_subjects и unresolved_episodes показывают неизвестность,
conservative_unknown_label_matches — совпадение тех же labels с известным эталоном
при unresolved output. Неизвестный эпизод корректного owner label не становится
ложным owner label. Эти счётчики не доказывают смысл binding, не проверяют точную
текстовую привязку и не заменяют anchored/relations exact или итоговые пороги.
Одинаковые labels разных людей требуют отдельной оценки связей и evidence.

## Проверка и следующий результат

Проверены все восемь contrasts, отсутствие ложного verified-флага, bare/foreign
proofs, stale fence, сохранение raw proof indices после dedup и независимые
unknown/owner counters. Прежние v1/v2 схемы и scores сохраняются.

Следующий законченный срез — явная версия model request/schema с owner_binding,
проверка отсутствия oracle metadata и отдельная модельная оценка binding modes,
оснований и owner promotion на этих contrasts вместе с regression cases.
Не утверждать, что источниковый ref сам подтверждает coreference. Все неверные
bindings и conservative unknown должны оставаться в отчёте. Новый holdout,
production inference и релиз этим прототипом не открываются.
