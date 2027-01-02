# Канонические источники: локальный компонент следующего контроля

После первого semantic профиля 14B подготовлен отдельный builder. Он
подключён к исследовательским probes только явным --canonical-evidence
и manifest canonical_evidence=true вместе с evidence-first/schema.
По умолчанию новый режим не включён, production не меняется. Полные результаты
прежнего профиля не исправляются и не пересчитываются. Новых LLM запросов нет.

`canonical_evidence_response_format` задаёт source_id/quote как `const`
неизменяемого входного массива. Нельзя приписать Owner/e1 к цитате,
подменить ID, порядок или число источников. `supported` остаётся свободным
boolean, а буквальные unsupported_parts и семантика проверяются прежним
parser. Для entailment question_gap фиксирован none согласно старому
контракту; для adequacy остаются все прежние допустимые значения.
Грамматика не подставляет правильный verdict и не доказывает следование.

`source_provenance` различает ClaimSubject и message speaker: отсутствующий
speaker остаётся Unknown даже при Subject=Owner. OtherPerson не является
JournalSpeaker и не подставляется вместо автора. Некорректное явное значение
роли не маскируется под Unknown. Scope считается full_message только при
равенстве quote реально предоставленному full_message_text; иначе excerpt
либо unknown. Полный контекст не обрезается. Не совпадающая с full text
цитата отвергается. Достоверность самого snapshot/revision обязан обеспечить
его loader; этот builder не подтверждает происхождение данных.

Expected labels не принимаются как аргумент и не попадают в output. Данные
не изменяются; копия canonical quote не меняется при поздней замене поля во
входном объекте. Trusted polarity/modality и интерпретация reported/direct
не создаются из gold и не добавляются как человеческая подсказка модели.

Девять unit-проверок выполнены с независимым Draft202012Validator из уже
закреплённого jsonschema 4.26.0, без новой зависимости. Проверены оба verdict,
подмена/потеря/дубликаты/порядок источников, неизменный strict parser,
разделение ролей, scope и отсутствие gold leakage. Ruff проходит.
Это проверка JSON Schema standard, **не** доказательство совместимости
конкретного native converter или успеха LLM: отдельного schema/grammar
executable в pinned runtime нет, native preflight ещё предстоит.

Транспортная связка отдельно проверена синтетическими API responses для
обоих verdict: schema зависит от конкретных sources, semantic user payload
не меняется, gold labels и выдуманные роли не добавляются. Missing strict
flags или floor отвергаются до обращения к transport. В case/result
сохраняется SHA-256 схемы; верхний response_format у case-specific labeled
report равен null, чтобы не выдавать generic schema за фактическую.
Прежние defaults и parser/score guard не изменялись.

Следующий проверяемый этап — отдельно зарегистрированный native preflight
и полный контроль с реальным происхождением source context, прежними 49/49 и 16/16,
всеми неуспехами первого профиля и новой выборкой. Нельзя объявить этот
компонент исправлением 9 семантических ошибок или включить production.
Публикация ранее подготовленной текстовой сводки ожидает ответа владельца
после двух отказов auto-review; новые API-трассы не выгружались.
