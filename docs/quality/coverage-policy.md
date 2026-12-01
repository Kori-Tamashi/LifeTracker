# 🌿 Покрытие и уровни тестирования

Политика цикла после beta.2: **unit ≥90% строк Domain/Application каждого предметного модуля; integration ≥75% строк Infrastructure каждого модуля**. Общий процент проекта не заменяет порог отдельного модуля. Отчёты разных уровней не объединяются. Отсутствующая сборка или тестовый проект — ошибка, а не нулевой знаменатель. Сборки с одними декларациями и нулём исполняемых строк остаются в отчёте.

## Наборы и зависимости

- `tests/unit/backend` — чистые политики и application-сценарии с пассивными портами. Нет SQLite, HTTP, real process или файлового адаптера. Проверка графа запрещает транзитивно принести инфраструктуру через shared fixture.
- `tests/integration/backend` — настоящий SQLite, HTTP loopback, реальные транзакции, rollback и восстановление. Каждый fixture создаёт собственный временный синтетический профиль и освобождает ресурсы.
- `tests/architecture/backend` — правила ссылок/сборок и отрицательные fixtures. Эти проверки не увеличивают продуктовое покрытие.
- `tests/support/backend` — общие контракты репозитория, builders и object mothers. Тесты не ссылаются на другие тестовые сборки ради данных.
- E2E через отдельный процесс и native macOS-набор развиваются следующим срезом; HTTP integration не выдаётся за полную GUI-приёмку.

Детроитская школа — основной подход: реальные доменные значения и наблюдаемый результат. Лондонская школа применяется к значимым взаимодействиям через порты: не создавать новый источник при replay, не обращаться к адаптеру при невалидной команде, сохранить watermark/expiry при continuation. Проверка количества вызовов дополняет проверку бизнес-результата.

`JournalSamples` — object mother типовых синтетических состояний; `ExtractionCandidateBuilder` явно задаёт изменяемые поля claims. SQLite tests используют lifecycle fixtures. Паттерн выбирается по задаче, а не добавляется в каждый тест формально.

## Команды

Сначала один раз выполнить locked restore, форматирование и build. Runner ниже запускает уже собранные DLL и не вызывает MSBuild/restore:

```sh
sh tools/dotnet.sh restore --locked-mode
sh tools/dotnet.sh format --no-restore --verify-no-changes
sh tools/dotnet.sh build --no-restore
python3 tools/test_backend.py unit --coverage --output var/quality/unit
python3 tools/check_coverage.py unit var/quality/unit
python3 tools/test_backend.py integration --coverage --output var/quality/integration
python3 tools/check_coverage.py integration var/quality/integration
python3 tools/test_backend.py architecture
```

Для повторного запуска выбрать новый каталог результатов; старые отчёты не переиспользуются. Runner требует полный успешный summary, минимум один тест, ноль skipped/failed и неизменные DLL после инструментирования. Каждый проект пишет в собственный каталог, поэтому отчёты не перезаписывают друг друга. `--baseline` у coverage checker разрешает только измерение до усиления тестов; не использовать его для допуска CI/CD.

Коллектор — закреплённый `coverlet.MTP 10.1.1`, [параметры пакета](https://www.nuget.org/packages/coverlet.MTP/10.1.1). Native MTP integration описана в [документации .NET](https://learn.microsoft.com/dotnet/core/testing/microsoft-testing-platform-code-coverage). Исключаются тестовые сборки и тестовый support, а не неудобные участки продукта; отдельно проверяется присутствие всех production assemblies соответствующего слоя. Сгенерированный компилятором код обрабатывается стандартным коллектором. Покрытие ветвей и мутации — отдельные сигналы качества; процент строк не доказывает правильность всех ветвей.

## Измерение backend на текущем срезе

| Модуль | Unit: покрыто/строк | Unit % | Integration: покрыто/строк | Integration % |
| --- | --- | --- | --- | --- |
| Journal | 330/345 | 95,65 | 492/496 | 99,19 |
| State | 227/245 | 92,65 | 241/271 | 88,93 |
| Operations | 16/17 | 94,12 | 350/363 | 96,42 |
| Shared | 6/6 | 100 | 465/493 | 94,32 |

121 unit и 160 integration tests; шесть architecture tests учитываются отдельно. Исходный набор 251 сценарий сохранён, добавлены 36 unit-сценариев. До расширения unit baseline составлял 52,75% Journal, 73,88% State, 70,59% Operations и 66,67% Shared. Измерение Swift, mutation checks, E2E и удалённый новый CI ещё не завершены — эти проценты относятся только к backend.
