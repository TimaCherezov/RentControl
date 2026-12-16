# RentControl

## О проекте

RentControl — сервис аренды инструментов и оборудования. Пользователь выбирает товар и даты, бронирует единицу в пункте выдачи и оплачивает депозит — после оплаты бронь подтверждается. Бэкенд — микросервисы на .NET 10, фронтенд — SPA на React.

## Стек

| Слой | Технологии |
|---|---|
| Бэкенд | .NET 10, ASP.NET Core, EF Core + PostgreSQL, MassTransit + RabbitMQ (Transactional Outbox/Inbox, retry/DLQ), SignalR |
| Авторизация | JWT (RS256): `Main.Api` подписывает токены и раздаёт публичные ключи через JWKS, остальные сервисы проверяют их по JWKS |
| Фронтенд | React 19, TypeScript, Vite, TanStack Query, Tailwind CSS, `@microsoft/signalr` |
| Наблюдаемость | OpenTelemetry: Jaeger (трейсы), Prometheus + Grafana (метрики) |
| Тесты | xUnit: юнит (`RentControl.UnitTests`), интеграционные (`RentControl.IntegrationTests`), e2e (`RentControl.E2ETests`) |
| Запуск и деплой | .NET Aspire (`RentControl.AppHost`), Docker + Kubernetes (minikube), GitHub Actions |

## Структура репозитория

- `src/backend/RentControl/` — solution: `Main.Api`, `Payments.Api`, `Realtime.Api`, `Main.Worker`, `*.Model` (модели и миграции), `RentControl.AppHost`, `RentControl.ServiceDefaults`, тесты;
- `src/frontend/RentControl/` — фронтенд (React + Vite);
- `k8s/` — манифесты деплоя; `.github/workflows/` — CI/CD.

## Быстрый старт

```bash
dotnet build src/backend/RentControl/RentControl.sln
dotnet run --project src/backend/RentControl/RentControl.AppHost
```

AppHost поднимает сервисы, PostgreSQL, RabbitMQ и фронт одним запуском (адреса — в дашборде Aspire). Нужны Docker и Node.js. Подробности по тестам и метрикам — в [AGENTS.md](AGENTS.md).

## Деплой и CI/CD

Продукт деплоится как набор контейнеров в Kubernetes: пять сервисов (`Main.Api`, `Payments.Api`, `Main.Worker`, `Realtime.Api`, фронт) плюс Postgres и RabbitMQ. Манифесты лежат в [`k8s/`](k8s/), namespace — `rentcontrol`; локально вручную стек поднимается через `./k8s/deploy.sh` (minikube), подробности — в [k8s/README.md](k8s/README.md).

CI/CD — GitHub Actions, конфигурация в [`.github/workflows/`](.github/workflows/):

| Workflow | Триггер | Что делает |
|---|---|---|
| `build.yml` | pull request | сборка solution → юнит-тесты → интеграционные → e2e |
| `release.yml` | push в `main` | инкрементит версию (`v0.1.0`, `v0.1.1`, …), ставит git-тег и собирает 5 Docker-образов в GHCR (`ghcr.io/<repo>/main.api:<тег>` и т.д.) |
| `deploy.yml` | ручной запуск с тегом | проверяет тег, на self-hosted runner'е применяет `k8s/` и переключает образы (`kubectl set image`) на выбранный релиз, ждёт rollout |

Цикл такой: PR проходит проверки → merge в `main` создаёт тег и образы в GHCR → ручной запуск `deploy.yml` выкатывает выбранную версию в кластер.

## RabbitMQ: топология

MassTransit создаёт `fanout-exchange` для каждого типа сообщения и связывает его с очередями соответствующих consumers.

| Сообщение | Очередь → Consumer | Error queue |
|---|---|---|
| `OrderCreated` | `order-created` → `Payments.Api` | `order-created_error` |
| `InvoiceCreated` | `invoice-created` → `Main.Worker` | `invoice-created_error` |
| `PaymentSucceeded` | `payment-succeeded` → `Main.Worker` | `payment-succeeded_error` |
| `OrderChanged` | `order-changed` → `Realtime.Api` | `order-changed_error` |
| `Fault<OrderCreated>` | `order-created-fault` → `OrderCreatedFaultConsumer` | `order-created-fault_error` |
| `Fault<InvoiceCreated>`, `Fault<PaymentSucceeded>` | `worker-message-fault` → `WorkerMessageFaultConsumer` | `worker-message-fault_error` |
| `Fault<OrderChanged>` | `order-changed-fault` → `OrderChangedFaultConsumer` | `order-changed-fault_error` |

## Retry и DLQ

- Единый extension `UseStandardMessageRetry` из `RentControl.ServiceDefaults` задаёт интервалы повторных попыток: **1, 5, 15, 30 и 60 секунд**. Используется в `Payments.Api`, `Main.Worker` и `Realtime.Api`.
- `UseMessageRetry` выполняет in-memory retry: сообщение остаётся unacked и повторно обрабатывается в том же процессе.
- После исчерпания попыток сообщение попадает в `<queue>_error` с информацией об ошибке.
- Ошибки десериализации (poison messages) также попадают в `_error`.
- Fault-consumer'ы логируют ошибки через `FaultLoggingExtensions.LogConsumeFault`, включая `MessageId`, `BookingId` и информацию об исключении.
- Автоматического повтора из DLQ нет. Для восстановления необходимо изучить сообщение и логи, устранить причину ошибки и повторно опубликовать сообщение с тем же `MessageId`.

## Идемпотентность и Outbox

- `InboxState` в `Payments.Api` и `Main.Worker` обеспечивает дедупликацию входящих сообщений по `MessageId`.
- `Realtime.Api` не использует Inbox, поэтому повторная доставка может привести к повторной отправке SignalR-уведомления.
- `OutboxMessage` сохраняет события в одной транзакции с изменением данных, обеспечивая надёжную публикацию после коммита.
- Дополнительная бизнес-защита реализована через `IsInvoiceCreated` и `BookingStatus == Confirmed`.
- Для RabbitMQ-консьюмеров используется Inbox MassTransit и бизнес-проверки. Отдельное состояние необходимо для периодических задач, у которых нет входящего сообщения.

## Периодические задачи

`StaleBookingCanceller` — `BackgroundService` в `Main.Worker`. Каждую минуту через `PeriodicTimer` создаёт scope и запускает `StaleBookingProcessor`, в котором находится основная логика обработки.

**Условие отмены:** бронирование переводится из `Pending` в `Cancelled`, если счёт ещё не создан (`!IsInvoiceCreated`), а `StatusChangedAt` старше 30 минут.

### Состояние и Lease

`WorkerTaskStates` хранит состояние фоновых задач по ключу `(TaskName, EntityId)`:

- `Status`: `Processing`, `Completed`, `Failed`;
- `Attempts`, `LastUpdated`, `LastError`;
- `LeaseOwner`, `LeaseExpiresAt`.

Захват задачи выполняется атомарно в PostgreSQL:

- Lease действует 2 минуты и защищает от параллельной обработки;
- после истечения Lease задача может быть захвачена повторно;
- завершённые задачи (`Completed`) повторно не обрабатываются.

### Безопасность отмены и обработка ошибок

Перед отменой выполняется условный `UPDATE` с проверкой текущего статуса брони, отсутствия счёта и совпадения `StatusChangedAt`. Это compare-and-swap (CAS), который предотвращает отмену брони, если её состояние успело измениться.

При успешной отмене в одной транзакции изменяется бронь, публикуется `OrderChanged` через EF Outbox и задача переводится в `Completed`.

При ошибке задача переводится в `Failed`, Lease освобождается, а текст ошибки сохраняется в `LastError`. Следующий запуск может повторить обработку. Ошибки доступны в состоянии задачи и структурированных логах.