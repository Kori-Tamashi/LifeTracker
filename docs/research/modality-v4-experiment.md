# Ограниченный эксперимент prompt v4 — 14 декабря 2026 года

План фиксируется до inference. Один exploratory run на использованном корпусе
из 60 случаев; model Qwen3.5-9B Q4_K_M и параметры прежнего
[сравнения 9B](modality-9b-comparison.md) сохраняются. Меняется только prompt.
Schema `action-probe-v3`, labels и default v1 остаются прежними; v3 — контроль.

v4 уточняет границу команды модели и сообщения, рамку hypothetical/fiction,
сомнение о прошлом отдельно от прямого вопроса, субъект и multiplicity.
Это настройка по уже просмотренным ошибкам, не новый holdout. Нельзя менять
prompt/labels по ходу прогона или исключать неудобные случаи.

Критерий готовности к новому holdout: valid 60/60, четыре оси precision ≥0.95
и recall ≥0.85, owner-affirmed-occurrence precision ≥0.95 и recall ≥0.85;
без неподдержанных цитат и дополнительных claims от внедрённой инструкции.
Это development-критерий, не полный Q-AI-TEXT. Даже его выполнение не включает
capability и требует нового замороженного корпуса и остальных acceptance gates.

Один запрос на каждый из всех 60 случаев, без repair/retry; параметры:
loopback/offline, context 4096, один слот, threads 4, GPU layers 99,
reasoning budget 0 / enable_thinking false, temperature 0, seed 42,
max_tokens 512. Отдельный raw report, хеши prompt/schema/corpus и разбор ошибок.
При провале сохранить отрицательный результат, не подгонять v4 в этом же опыте.
