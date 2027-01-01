# Native BGE для перераспределения бюджета 10 ГБ

## Предрегистрация v1

Владелец разрешил уменьшить retrieval/runtime ради более качественной общей
LLM, сохранив все критерии. [ADR-015](../architecture/decisions/ADR-015-shared-local-llm.md)
и прежние отрицательные решения не отменяются. Это ресурсная квалификация,
не новый генеративный прогон и не включение модели в продукт.

Кандидат — [ggml-org/bge-m3-Q8_0-GGUF](https://huggingface.co/ggml-org/bge-m3-Q8_0-GGUF),
ревизия `9eba04c5d75ba5a1595e45de734d36bef4e5cb98`, файл bge-m3-q8_0.gguf,
634 553 760 байт, SHA-256
`aa473d51f451a22f0fcf39ba3330c14bed38a385712b1113440f69df4047a173`.
Лицензия MIT по metadata/card; происхождение конверсии заявлено издателем,
самостоятельная реконструкция не выполнялась. Используется уже закреплённый
llama b12870; все runtime файлы проверяются по прежним хешам.
[Native API](https://github.com/ggml-org/llama.cpp/blob/b12870/tools/server/README.md)
поддерживает CLS pooling и нормированные embeddings. Новые установщики,
другие runtime или сторонние исполняемые файлы не запускаются.

Параметры до inference: CLS, L2, ctx/batch/ubatch 512, parallel=1, threads=4,
ngl=99. Tokenizer встроен в GGUF; add_special/parse_special включены в
соответствии с HF added special tokens. Bridge отправляет token IDs, обрезает
до 512 с сохранением BOS=0/EOS=2, как прежний truncation=512.
Все HTTP обращения строго loopback, без proxy/redirect; native endpoint и
bridge используют один случайный ephemeral credential. Он создаётся
автоматически, не публикуется и не является GitHub/ручным CI token.

Bridge — только Python stdlib; запускается с -S, без site-packages. Прежний
/embeddings {texts} -> float[1024][] контракт и порт IJournalMemoryEncoder
сохраняются. Src и слои приложения не меняются. Поставка Python framework
пока сохраняется в бюджете; PyTorch/Transformers исключаются только при
успехе реального bridge/Core прогона. Модели, runtime, backup/данные владельца
не удаляются. Реконструкция packaging и production lifecycle — следующий этап.

## Замороженные проверки

1. Три out-of-corpus operability текста: CLS vectors 1024 finite, L2 norm
   отклоняется от 1 не более 1e-4; запрос без credential обязан дать 401.
   При интерфейсном сбое последующие фазы не выполняются, raw logs сохраняются.
2. Сравнение с историческим BGE PyTorch CPU (4 threads) по 53 текстам:
   все уникальные entry/query тексты корпуса 35/16 плюс пять boundary cases
   (кириллица, диакритика, emoji, whitespace, literal special tokens, длинная
   запись; отдельные строки могут совмещать эти свойства). Все token IDs после
   truncation должны совпасть; cosine каждого native/reference вектора >=0,999,
   обе нормы в пределах 1e-4. Все rows остаются в знаменателе. Референсный
   процесс разрешён только для сравнения, не является частью кандидата поставки.
3. Реальный JournalRetrievalProbe через неизменный LocalJournalMemoryEncoder,
   Application/Infrastructure и SQLite: прежние byte-identical корпуса
   35 entries/16 queries и 1035/16. Свежий frozen corpus 11 entries/8 queries
   добавляет новые тексты и проверки профиля/персоны/старой ревизии/pending.
   Это синтетическая разметка разработчика, не независимая экспертная приёмка.
   Прежний абсолютный минимум recall@8 >=0,90 не снижается; для эквивалентности
   успешному baseline этот эксперимент требует 1,00 во всех трёх наборах,
   все gold IDs присутствуют, нет запрещённых/чужих/pending/superseded источников,
   не более восьми hits. Errors, пропуски и дубликаты не исключаются.
4. Новый расчёт inventory сохраняет ASR/VAD, self-contained app, весь runtime,
   Python stdlib/framework и резерв данных 250 МБ. Встроенный tokenizer не
   считается второй раз, общие runtime файлы учитываются один раз для двух
   процессов. Bridge bytes и дополнительный резерв notices/доставки включаются.

При провале vector comparison все заранее запланированные Core наборы ещё
выполняются как диагностические, общий AND gate остаётся false. Повторная
настройка по результатам запрещена. Сначала чистый коммит протокола/inputs/кода,
затем один запуск в новый каталог, без перезаписи отчётов. Все свои процессы
останавливаются finally; чужие процессы не затрагиваются.

## Следующая общая LLM при успехе ресурcного этапа

Официальный [Ministral 3 14B Q4_K_M](https://huggingface.co/mistralai/Ministral-3-14B-Instruct-2512-GGUF),
ревизия `74fac473c43357d7fb2671713608183cc72496d0`,
Ministral-3-14B-Instruct-2512-Q4_K_M.gguf: 8 239 593 024 байта,
SHA-256 `824e0f3373e69b84f2cae46fdcb9bd1ebc6ab3bfc7acc125d818b7b8178cc613`.
Apache-2.0 по metadata. Это выбранный кандидат для будущей отдельной
предрегистрации; размер и число параметров не доказывают качество. В этом
ресурсном прогоне он не скачивается и не вызывается. Только текстовый режим,
без vision projector. Shared weights / один LLM process остаются обязательны.

Для следующего генеративного этапа обязательны прежние 49/49 entailment,
16/16 adequacy, минимум 0,90 score guard (не вероятность истинности), полная
проверка извлечения, новых ответов и независимая выборка. Нельзя объявить
старыми наборами независимую приёмку или включить production после одного
retrieval успеха. Полные install/RAM/voice p95/HTTP/GUI, отдельные unit 90% /
integration 75% по модулям, architecture/E2E и GitHub Actions CI/CD остаются
условиями реального следующего релиза.
