# Бесплатный ARM64-хост для beta.4

CircleCI Free: 30 000 кредитов в месяц, macOS M4 Pro medium, одна одновременная Mac VM. При исчерпании бесплатных кредитов задания блокируются. Платный Performance, карта и пополнение не разрешены. Реальный Free-тариф и остаток проверяются в аккаунте до запуска.

## Сохранение CI/CD

CircleCI предоставляет только временную ARM64 VM (Xcode 26.6 / macOS 26.5.1). Оркестратором остаётся GitHub Actions со всеми 13 jobs, порогами покрытия и прежней проверкой происхождения артефактов. В `.github/workflows` остаются CI и CD. CircleCI читает обязательную точку входа `.circleci/config.yml`; она загружает основную конфигурацию `configs/ci/circleci.yml` через continuation API. Запуск без явного `github_run_id` не выделяет Mac.

Хост служит до 60 минут и не более 13 нативных заданий: шесть для исходного CI, шесть для проверки продуктовой main и одно для CD. Каждый раннер регистрируется как ephemeral для одного задания, его локальные файлы уничтожаются после завершения. Архив официального GitHub runner закреплён по версии и SHA-256. Образ проверяется на ARM64 и macOS не ниже 26.

## Подключение

1. Войти в CircleCI и выбрать личный Free workspace. Убедиться в бесплатной квоте, отключённой платной оплате и отсутствии карты.
2. Подключить проект LifeTracker через существующую GitHub OAuth-интеграцию CircleCI. Новый GitHub App не требуется.
3. Выбрать `.circleci/config.yml` из release/0.1.0-beta.4 и проверить поддержку setup workflows. Основная конфигурация хранится в configs/ci. Разные имена параметров setup и continuation предотвращают конфликт значений при ручном запуске.
4. Перед запуском владелец подтверждает одноразовую регистрацию хостовых GitHub Actions runners на инфраструктуре CircleCI. Свежий регистрационный ключ хранится только как masked environment variable LIFETRACKER_RUNNER_REGISTRATION_TOKEN; PAT не нужен. Передача этого ключа новому провайдеру требует отдельного подтверждения.
5. Отправить готовые workflows и закрепить их ревизию. Передать GitHub run ID параметром CircleCI. Прогнать исходный CI, проверить официальный архив, обновить продуктовую main проверенным деревом и выполнить CD.
6. Проверить все задания, опубликованный архив и тег. Если процесс остановлен до выполнения задания, удалить оставшийся offline runner через настройки GitHub.

## Источники

- https://circleci.com/docs/guides/plans-pricing/credits/
- https://circleci.com/changelog/free-plan-default-macos-resource-class-changes-to-m4pro-medium-on-november/
- https://circleci.com/docs/guides/execute/using-macos/
- https://circleci.com/docs/guides/orchestrate/pipelines/
- https://github.com/actions/runner/releases/tag/v2.339.1

Это подготовленная конфигурация; выполнение на реальном хосте ещё не квалифицировано.

The ephemeral registrations share a stable workspace path on one VM. Each job directory is removed before the next registration; this preserves absolute compiled paths without retaining the previous job files.
