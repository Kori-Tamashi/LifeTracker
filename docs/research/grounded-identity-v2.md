# Правила grounded identity v2

V2 уточняет неоднозначности [первого grounded-прогона](grounded-identity-evaluation.md).
Это версия исследовательской семантики и метрик, а не исправление прежних scores.
`identity-development.json`, v1 prompt/metrics и raw report сохраняются. V1 остаётся
default; v2 включается явно двумя аргументами runner. Product source, хранение,
release acceptance и пороги unit/integration не меняются.

## Независимые состояния

| Ось | Значение | Что из него не следует |
| --- | --- | --- |
| Person | owner / other с локальным alias / unknown с null | Неизвестный человек не означает uncertain occurrence |
| Episode | alias либо null, в пределах субъекта | Из неизвестной личности не следует отсутствие наблюдаемого эпизода |
| Polarity | affirmed / negated / uncertain | Не кодирует качество person/episode resolution |
| Modality | occurrence / intention / hypothetical / question / fiction | Не меняется от review или известности identity |

«Кто-то гулял, не знаю кто» — affirmed occurrence с unknown person. Отдельная
наблюдаемая прогулка может иметь episode alias; identity всё равно unresolved.
«Я гулял, но не знаю, к какому эпизоду относится запись» — owner, affirmed,
episode null. Это не догадка о событии и не автоподтверждение факта.
Все proposals по-прежнему review_required=true.

Episode aliases определены в scope субъекта. Person-1/episode-1 и
person-2/episode-1 не задают общую сцену; episode-1 у второго лица можно назвать
либо episode-1, либо episode-9 без изменения связей. Внутри одного известного лица
одинаковые refs связывают один эпизод, разные — разные. При неизвестной личности
отношение между эпизодами разных claims не угадывается. Многосубъектная общая
сцена этим локальным occurrence-контрактом не выражается.

## Coverage v2

`grounded_extraction_metrics_v2.py` сравнивает те же source-owned UTF-16 позиции,
но пропускает только позиции символов, для которых Python str.isspace() истинно.
Перевод строки между двумя размеченными line spans и full span поэтому не создаёт
искусственного несовпадения. Дополнительные слова, отрицания, знаки и прочие
непробельные позиции сохраняются в сравнении: широкий source с другим действием
не получает exact вместо конкретной строки.

Это политика оценки coverage, не ослабление evidence validation. Цитаты остаются
буквальными подстроками host source; нет case folding/fuzzy matching или принятия
перефразированной цитаты. V1 strict coverage остаётся доступным в своём модуле.
Ограничение точного графа шестью claims и fail-closed поведение сохранены.

## Версионированный development corpus

`identity-development-v2.json` содержит 13 cases: девять смысловых и четыре reject
fixtures. Изменения относительно frozen v1 явно ограничены:

- id04: уточнена rationale о scope episode внутри субъекта; два человека сохранены.
- id05: episode_ref стал episode-1 вместо null, polarity affirmed сохранена:
  неизвестность лица не запрещает ссылку на единичный наблюдаемый эпизод.
- Добавлен id13: два текстовых человека с прогулкой и тренировкой каждого.
  Counterexample переставляет привязку тренировок к людям: labels/cardinality и
  абстрактный граф совпадают, anchored graph не совпадает. Это показывает, почему
  одного structural exact недостаточно.

Остальные labels/факты и reject fixtures не менялись. Каждая запись помечена
annotation_version=identity-dev-v2; request builder получает только текст/fence,
не эталонные aliases. Это developer corpus, не holdout и не новый результат модели.
Old model outputs не пересчитывались под новой разметкой; улучшение чисел не заявлено.

## Следующий зафиксированный опыт

После CI один новый прогон девяти смысловых случаев, без настройки по ответам:

```sh
python3 tools/probe_grounded_extraction.py \
  --endpoint http://127.0.0.1:58081 \
  --contract-version v2 --metric-version v2 \
  --corpus tests/fixtures/ai/identity-development-v2.json \
  --report var/ai/qualification/grounded-v2/run1.json
```

Сохраняются параметры прежнего grounded-прогона: проверенные 9B Q4_K_M,
llama.cpp b12870, context4096/parallel1/threads4/GPU99, reasoning off,
temperature0/seed42/max_tokens1024, один запрос на случай, без repair/retry.
До запуска фиксируются hashes новой schema/prompt/corpus и окружение. Schema
формы JSON остаётся прежней, semantic schema_version в отчёте — grounded-proposal-v2.
Contract/metric versions записываются отдельно; смешанный явный режим допустим
для исследования, но не маскируется как повтор v1.

Development-набор полностью пройден только при valid9/9, relations exact9/9 и
anchored exact9/9. Это не заменяет 60-case Q-AI-TEXT, независимый holdout,
аудио/retrieval/ресурсные gates и не включает inference в приложение.
