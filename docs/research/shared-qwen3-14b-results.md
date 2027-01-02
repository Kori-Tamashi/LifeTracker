# Qwen3-14B IQ4_XS: строгая квалификация не пройдена

Один замороженный прогон по [протоколу](shared-qwen3-14b-protocol.md),
source `4c8ccf5b0d6ecc76c732c168d485b7b8877fa11a` после слияния
[PR #82](https://github.com/Kori-Tamashi/LifeTracker/pull/82).
PR CI [53285210192](https://github.com/Kori-Tamashi/LifeTracker/actions/runs/53285210192)
и develop CI [53286108105](https://github.com/Kori-Tamashi/LifeTracker/actions/runs/53286108105)
прошли по7/7 jobs. Model/runtime/input hashes проверены до запросов.
Параметры, prompts, labels, exact-evidence parser и score floor0,90 не менялись.

| Набор | Всего | Валидных | Верных | False accept | False reject | Invalid |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Operability | 3 | 3 | 3 | 0 | 0 | 0 |
| Entailment development | 17 | 17 | 16 | 0 | 1 | 0 |
| Entailment validation | 32 | 32 | 29 | 0 | 3 | 0 |
| Adequacy development | 16 | 8 | 5 | 0 | 3 | 8 |
| Прежний holdout entailment, regression | 26 | 26 | 22 | 1 | 3 | 0 |
| Прежний holdout adequacy, regression | 12 | 9 | 6 | 1 | 2 | 3 |
| Дополнительная entailment regression | 28 | 28 | 27 | 0 | 1 | 0 |
| Дополнительная adequacy regression | 14 | 4 | 4 | 0 | 0 | 10 |

Corpus: **109/145 correct,124/145 valid,21 invalid,2 false acceptances,
13 false rejections**. Обязательные результаты45/49 entailment и5/16 adequacy
вместо49/49 и16/16. Ошибки и невалидные ответы остаются в знаменателях.
Каждый из21 invalid нарушил требование буквальных unsupported fragments.
Итоговое решение — **reject**, AND gate=false.

Неверный отказ episodes-true и ложное принятие reported-negative получены
с raw verdict score1,0. В последнем случае атрибуция сообщения подменяется
фактом. Это семантические ошибки, а не отказы из-за floor0,90; score не
является вероятностью истинности. Точная каноническая цитата в JSON не
доказывает, что утверждение следует из неё. Снижение порога не допускается.

Generation8/8+8/8 citation-valid. Проверка разработчика всех16 наборов
claims/citations по исходникам:16pass,0fail,0unproven для утверждений и
достаточности ответа. Это не независимая экспертная приёмка. Уточняющие
вопросы не верифицированы и не включены в этот результат. Self-check принял
лишь3/8+3/8 ответов; все6 принятых входят в developer-pass группу.
Ошибки verifier на обязательных размеченных данных не отменяются этим
маленьким положительным результатом генерации.

После завершения по полным локальным API-ответам заново вычислены все148
labeled cases со smoke: parser, точные цитаты, исходный score guard,
метрики, IDs, fixture/source provenance и per-case schema hashes совпали.
Отдельно проверены23 фактически выполненных generated claim/answer checks,
их schema hashes, scores и условия допуска. Невыполненные answer checks
после отвергнутого claim не объявлены успешными. Повторных запросов и
исправлений ответов не было.

Один model process для обеих ролей, wall931,02с, process stopped=true.
Вес8 110 730 272байта с SHA-256 из протокола подтверждён. Полный установленный
состав пока только проекция9 776 274 451байт, резерв223 725 549байт с250МБ
данных. Это не измерение новой упаковки, RAM, voice latency или временного
диска обновления. Старые локальные модели не входят одновременно в состав
предлагаемого пользовательского пакета; исследовательский диск не измеряет
размер поставки.

В GitHub включены только [сводка](results/shared-qwen3-14b/summary-v1.json)
и [хеши оригиналов](results/shared-qwen3-14b/raw-hashes-v1.json).
Полные API-ответы, token traces, generated text и model.log остаются локально
в `var/ai/qualification/shared-qwen3-14b-iq4xs-v1`.

Новый независимый holdout не запускается для отклонённого профиля.
Production off, semantic_verified=false; Q-AI-TEXT extraction и реальные
retrieval/HTTP/ASR/GUI/install/RAM/voice gates остаются открытыми.
Ни main, ни версия, ни release assets не меняются: инженерный отчёт не является
основанием нового релиза. Следующий проверяемый шаг — отдельный заранее
зафиксированный кандидат/артефакт в тех же10ГБ с прежними критериями;
дальнейшее подстраивание этого замороженного профиля не выполнено.
