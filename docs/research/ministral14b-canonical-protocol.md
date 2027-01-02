# Второй semantic control 14B: канонические цитаты

Этот прогон изолирует влияние source-copy контракта после первого полного
14B неуспеха. Веса, semantic instructions, parser, generation prompt,
самплер и все source/claim/question/gold данные не меняются. Меняется только
response_format verifier: исходные source_id/quote заданы как const,
entailment question_gap=none согласно прежнему правилу. Supported остаётся
свободным boolean; unsupported_parts и семантика проверяются прежним parser.
Никакие роли, polarity/modality или labels не добавляются в model user input.
Source-provenance builder в этот запрос не подключается: выдумывать автора
или объявлять EvidenceSpan полным сообщением нельзя.

[Manifest](../../tools/qualification/journal-retrieval/shared-ministral14b-canonical-v3.json)
фиксирует canonical_evidence=true вместе с evidence_first/evidence_schema,
те же pinned model/runtime hashes и бюджет 9 905 137 203 байта с резервом
данных 250 МБ. Это по-прежнему проекция, не новый installer/RAM proof.
Один process/файл весов для генерации и проверки. temperature=0,seed=42,
ctx=4096,parallel=1,threads=4,ngl=99,reasoning off/budget=0,
verification 1024 tokens/generation 512. Floor 0,90 сохраняется как score
выбранных verdict tokens, не вероятность истинности; grammar меняет процесс
вывода, поэтому score не сравнивается напрямую с прошлым свободным форматом.

До запросов коммитятся все входы/код. Сначала прежние три out-of-corpus
operability пары: требуется3/3 valid/correct, иначе corpus не запускается.
После них выполняется вся прежняя матрица145 labeled cases: обязательные
17/17+32/32 entailment и16/16 adequacy, старые26/26+12/12 и28/28+14/14
регрессии; все valid/correct, ни одного пропуска/ошибки/ложного решения.
Затем обе группы8+8 генераций и каждый claim/adequacy check, на том же
процессе. Все16 ответов требуют desk review, не только допущенные self-check.
По одному запросу на case, без retries, изменения prompt или перегенерации.
После semantic провала остальные объявленные задачи продолжаются, AND gate
остаётся false. Исходные результаты не ремонтируются и не заменяются.

Все эти inputs уже известны: новый независимый holdout и внешняя семантическая
приёмка этим сравнением не подменяются. Даже полный успех только разрешает
следующую независимую проверку, полную extractor qualification и real
retrieval/HTTP/ASR/GUI/install/RAM/voice acceptance. Старые случаи с ошибками
атрибуции/поддержки остаются обязательными, не исключаются из знаменателя.

C# citation binary переиспользован после проверки идентичности src/.NET
project/config sources и успешного synthetic citation smoke; повторной
компиляции нет. Изменённые Python пути прошли29 targeted tests/Ruff в eda9ee2;
в этой регистрации исполняемый код не меняется. Native const-schema
совместимость проверяет operability; JSON Schema unit validation сама по
себе её не доказывает.

Вывод в новый локальный каталог shared-ministral14b-canonical-v3. API traces
не выгружаются в GitHub после прежних двух auto-review отказов; владелец разрешил публикацию
только сводки без API-ответов. Src/version/main/assets и данные
владельца не меняются, production off, semantic_verified=false. При втором
неуспешном semantic corpus профиле новые попытки того же gate останавливаются
до направления владельца. Это не завершение проекта и не разрешение релиза.
