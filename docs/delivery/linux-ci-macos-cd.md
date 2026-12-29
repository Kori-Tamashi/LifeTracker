# Разделение Linux CI и macOS CD

Решение владельца: Linux-проверок достаточно для интеграции. Очередь macOS
не должна блокировать PR, develop и стабилизацию релизной ветки.

CI выполняет lint, Linux build, unit, integration, architecture, E2E,
critical mutations и общий gate. Пороги покрытия каждого модуля сохраняются.

CD выбирает успешный Linux CI и его точный source SHA. До публикации CD
выполняет macOS build, Swift lint, unit, integration, architecture, E2E,
проверки упакованного приложения и формирует release-candidate. Предпочтителен
один стандартный macOS runner с последовательными проверками: повторные
запросы runner для каждой стадии не нужны. Promote не пересобирает кандидат.

Provenance кандидата должен раздельно связывать выбранный Linux CI run/attempt
и macOS qualification CD run/attempt с одним source SHA. Проверка одного Linux
run не заменяет доказательства macOS qualification перед публикацией.

Нужно обновить workflow, delivery verifier, отрицательные тесты provenance,
закрепление workflow и описание поставки. Старые успешные и отменённые runs
сохраняются историей; их нельзя объявлять квалификацией новой схемы.
