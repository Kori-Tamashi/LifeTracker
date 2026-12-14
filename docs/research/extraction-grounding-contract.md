# Исследовательский контракт оснований и identity

`tools/extraction_grounding.py` — чистый локальный прототип контракта, не
production adapter, новая миграция хранения или допуск ИИ. Проверяет следующий
срез после [полного regression-прогона](json-text-full-result.md).
В существующем Journal Domain `EvidenceSpan` уже получает цитату из исходника
по UTF-16 границам; прототип исследует, как передавать такие основания модели
без генерации строки quote. Product source и сохранённые данные не меняются.

## Основания принадлежат вызывающей стороне

`SourceContext.from_utf16(request_id, revision, text, boundaries)` создаёт каталог
`span-1`, `span-2`, … из переданного исходника. Границы — UTF-16 code units,
как в .NET EvidenceSpan. Выход за текст, пустой фрагмент, повтор границ и разрез
surrogate pair отвергаются. Каталог формирует host, не модель. Подготовка полезных
границ и сам выбор модели здесь не реализованы; тестовые границы явно заданы.

Модель возвращает ровно `request_id`, `revision`, `claims`. Fence и revision должны
совпасть. Каждый claim содержит ровно action, subject, subject_ref, episode_ref,
polarity, modality, evidence_refs. Нет полей profile_id, quote или команды записи.
Evidence refs должны существовать в этом каталоге и не повторяться. Quote/offsets
вычисляет прототип из исходника, поэтому изменение регистра моделью невозможно
в этом транспортном контракте. Это доказывает происхождение, не истинность labels.
Host обязан выделять уникальный request_id для каждого нового контекста и брать
актуальную revision; прототип не является хранилищем профилей или authorizer.

## Явная identity и неизвестность

Subject: owner, other или unknown. Owner использует только scoped alias `owner`;
other — локальный `person-N` либо null при неизвестном лице; unknown — только null.
Episode — локальный `episode-N` либо null. Эти aliases действуют только внутри
одного ответа, не являются ID реального человека или глобального события.
Модельные aliases остаются гипотезами: их согласованность не доказывает правильное
разрешение личности, а дополнительные вымышленные aliases не исправляются догадкой.

При ненулевых person/episode refs объединяются только claims с одинаковыми
explicit action/subject/person/episode/modality/polarity; evidence объединяется
без потери фрагментов. Разные эпизоды или люди остаются разными даже при тех же
трёх старых labels. Противоположная polarity для одного explicit occurrence и
modality отвергается, а не выбирается молча. Исправление рассказа требует отдельного
проверенного решения; оно не определяется порядком массива.

Если person или episode неизвестны, `identity_unresolved=true`: claims сохраняются
отдельно и не становятся owner фактом по умолчанию. Все результаты, включая
согласованные explicit aliases, имеют `review_required=true`. Никаких accepted,
reward, SQL/HTTP или автоматической записи этот контракт не создаёт. Существующий
OwnerActionPolicy и future Q-AI-TEXT не обходятся нормализацией.

## Что проверено и что дальше

Синтетические проверки: пересказ с объединением evidence, два настоящих эпизода,
два человека, unresolved identity без dedup/повышения, stale/foreign request,
неизвестные/repeated refs, поддельная цитата/глобальные ID, конфликт polarity,
пустой результат и UTF-16/surrogate boundaries. Проверки не являются модельными
метриками. Наличие normalizer не решает само semantic identity.

Следующий законченный срез — подготовка source catalogue и исследовательского
model request/schema с этими scoped refs, затем размеченный development-набор,
отличающий правильную/неправильную связь эпизодов и unknown. Не давать модели
готовые истинные person/episode IDs как скрытый oracle и не сравнивать новые
identity-метрики напрямую со старым tuple-only probe. Новый holdout и production
extractor остаются за отдельными gates. Слои src и действующие форматы хранения
этим прототипом не изменяются.
