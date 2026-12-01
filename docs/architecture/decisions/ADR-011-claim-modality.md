# ADR-011: модальность и допуск к действиям владельца

Статус: принято для внутреннего Journal Domain/store, 1 декабря 2026 года.
Не включает actual inference, начисление опыта, HTTP review или новый release.

## Основание

[Локальный эксперимент](../../research/local-extraction-probe.md) показал:
валидная цитата и JSON не мешают извлекателю сохранять намерения как события.
Полярность Uncertain недостаточна: сомнение о случившемся и желание сделать
что-то в будущем имеют разный смысл. Автоподтверждение не должно менять этот смысл.

## Решение

ExtractionCandidate получает независимую ClaimModality: Unspecified,
ReportedOccurrence, Intention, Hypothetical, Question, Fiction. Это результат
классификации, не вычисление по ключевым словам. Unspecified остаётся default
для старых callers/данных; отсутствие поля не становится ReportedOccurrence.
Отрицание случившегося сохраняет ReportedOccurrence + Negated;
план независимо от утверждения/сомнения остаётся Intention.

OwnerActionPolicy возвращает объяснимый disposition для candidate ID внутри
переданного extraction. Потенциальное основание собственного действия:
accepted, non-stale, Event, Owner, Affirmed, ReportedOccurrence. Иначе возвращает
причину отказа. Это необходимое структурное условие, не доказательство истины,
не успех квеста и не команда награды. Исторический accepted snapshot не является
активным: caller обязан брать последнюю current revision из repository.
Eligibility памяти остаётся отдельной: принятые намерения/отрицания/гипотезы
могут быть контекстом с сохранением типа, но не собственными действиями.

Модель может ошибочно выбрать саму модальность. Данный policy этого не исправляет;
Q-AI-TEXT и semantic validation/review остаются обязательны. Никакое поле не
разрешает сетевой fallback, диагноз или автоматическое начисление опыта.
[Диаграмма](../diagrams/uml-journal-claims.puml).

## Хранение и совместимость

Writer extraction envelope использует format=3; у каждого кандидата обязательна
Modality (включая явный Unspecified). InputMessageRevision также обязателен.
Reader format=1/2 принимает отсутствующее поле как Unspecified; nonzero modality
в старом format отвергается, чтобы не обходить version gate. Неизвестные enums
отвергаются Domain. Новая версия сохраняется и в history/stale revisions.
DDL, user_version и schema migrations не меняются. Старый reader откажется
читать format=3, а не молча потеряет новый смысл при downgrade.

Replay старых proposal сравнивает нормализованные snapshots, поэтому отсутствие
поля в format=1/2 не создаёт новый proposal. Старые edited review commands,
где все Modality=Unspecified, сохраняют точный fingerprint journal-review-v1;
frozen golden hash проверяется тестом. При любой explicit modality используется
journal-review-v2 с модальностью каждого edited candidate. Смена только Modality
с тем же semantic key — конфликт, не возврат старой успешной квитанции.
Confirm/reject без edited candidates сохраняют прежний fingerprint.

## Проверка и остаток

Domain tests: каждая modality, тип/субъект/полярность, pending/reject/stale,
неизвестный candidate и enum. Real SQLite tests: restart, review replay/conflict,
proposal collision, format1/2 upgrade/replay/correction, обязательность format3.
Полный локальный .NET прогон: 231 passed, 0 skipped; build без warnings/errors,
formatter verify passed. Remote CI проверяется на публикуемом head отдельно.

Person/Episode resolution, reward dedup и фактический inference остаются следующими
срезами. Policy не объединяет одинаковые action-кортежи и не выдаётся за
математический движок психологического анализа.
