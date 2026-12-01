# RentControl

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