# Architecture

## Layers (Clean Architecture)

```mermaid
flowchart LR
    Api[OrderManagement.Api<br/>controllers, auth, errors, Swagger] --> App
    Api --> Infra
    Infra[OrderManagement.Infrastructure<br/>EF Core, PostgreSQL, outbox] --> App
    App[OrderManagement.Application<br/>use cases, ports, validation] --> Domain
    Domain[OrderManagement.Domain<br/>entities, rules, events]
```

Dependencies point inward. The **Domain** has no dependencies. The **Application** layer defines *ports* (`IOrderRepository`, `IProductRepository`, `IUnitOfWork`, `IOrderQueries`, `IDomainEventHandler<T>`), and the **Infrastructure** layer implements them. The **API** is the composition root: it wires everything together with the built-in DI container and translates HTTP to and from use cases.

| Layer | Responsibility | Examples |
|---|---|---|
| Domain | Invariants and state transitions | `Order.Create` computes totals and rejects empty or duplicate lines. `Order.Cancel` only works from `Pending` or `Confirmed`. Every state change raises a domain event. |
| Application | Orchestrates one use case | `CreateOrderHandler`: validate, check idempotency, load prices, reserve stock, persist. |
| Infrastructure | Technical details | EF Core mappings, atomic stock `UPDATE`s, transactions, outbox persistence and dispatch. |
| API | HTTP concerns | Routing, `Idempotency-Key` header, mapping results to status codes, authentication, rate limiting. |

### SOLID in practice

- **S**: each handler implements one use case, and the controllers only translate HTTP.
- **O**: new async behaviour is a new `IDomainEventHandler<TEvent>` registration, with no change to the outbox processor.
- **L / I**: ports are small and role-specific. For example, reads (`IOrderQueries`) are separate from writes (`IOrderRepository`).
- **D**: Application depends on abstractions, and EF Core and PostgreSQL are interchangeable details. This is what lets the handlers be unit-tested with mocks.

## CQRS, and why it is a light version

Commands and queries take different paths:

- **Commands** (`CreateOrder`, `CancelOrder`) load the **aggregate** through a repository, apply domain rules, and save in a transaction.
- **Queries** (`GetOrderById`, `ListCustomerOrders`) never load aggregates. `IOrderQueries` projects straight to DTOs with `AsNoTracking()`, selecting only the needed columns.

Both sides use the **same database and model**. A separate read store (projections fed by the outbox events) would add eventual consistency and operational cost that this domain does not need yet. The split still pays off: the read side can move to a read replica, a cache or a denormalised view without touching the command side.

There is no mediator library (MediatR has had a commercial license since 2025, and one is not needed here). Handlers are plain classes injected into the controllers. Cross-cutting concerns live in ASP.NET Core middleware, and validation is called explicitly with FluentValidation.

## Error handling

- **Expected failures** (validation, not found, insufficient stock, a status that cannot be cancelled) are returned as `Result<T>` values with a typed `Error`. They are not exceptions. The API maps them to `400`, `404`, `409` or `422` [problem details](api.md#errors), each with a stable machine-readable `code`.
- **Unexpected exceptions** reach `GlobalExceptionHandler`, which logs the full exception and returns a generic `500` with only a `traceId`. Stack traces and messages are never exposed.
- Optimistic-concurrency failures become `409` ("modified by another request, please retry").

## Main flows

### Create order

```mermaid
sequenceDiagram
    participant C as Client
    participant API as OrdersController
    participant H as CreateOrderHandler
    participant DB as PostgreSQL
    C->>API: POST /api/orders (Idempotency-Key)
    API->>H: CreateOrderCommand
    H->>H: validate, merge duplicate lines, hash payload
    H->>DB: order with (customerId, key)?
    alt already exists
        H-->>API: original order (replayed) → 200 + Idempotent-Replayed
    end
    H->>DB: load products (prices, stock)
    H->>H: unknown product → 422, not enough stock → 409
    rect rgb(235, 245, 255)
    note over H,DB: one transaction
    H->>DB: UPDATE Products SET Stock = Stock - q WHERE Id = @id AND Stock >= q (per line, ordered by id)
    H->>DB: INSERT Order + Items + OutboxMessage(OrderCreated)
    end
    H-->>API: order → 201 Created + Location
```

- The atomic conditional `UPDATE` is the authoritative stock check. The database row lock serializes concurrent buyers of the same product, so stock can never go negative (a `CHECK` constraint backs this up). If any line fails, the whole transaction rolls back.
- Lines are processed **sorted by product id**, so two concurrent orders always lock rows in the same order and cannot deadlock.
- **Concurrent duplicates**: if two requests with the same key both pass the idempotency check, the unique index `(CustomerId, IdempotencyKey)` rejects the second insert. Its transaction, including the stock reservation, rolls back, and the handler returns the winning order.

### Cancel order

The order is loaded, `Order.Cancel` checks the status, the reserved stock is returned with atomic `UPDATE`s, and the order is saved with an optimistic-concurrency check on `Version`, all in one transaction. If the order changed meanwhile (for example, the async processor confirmed it), the save fails, everything rolls back, and the client gets `409` and can retry. Cancelling an already cancelled order returns it unchanged, so cancellation is idempotent.

## Asynchronous processing: transactional outbox

```mermaid
flowchart LR
    subgraph tx[Same DB transaction]
        A[Order state change] --> B[(OutboxMessages)]
    end
    B --> P[OutboxBackgroundService<br/>polls every 5s]
    P --> D[OutboxProcessor<br/>deserialize, dispatch]
    D --> H1[ProcessOrderOnOrderCreated<br/>Pending → Confirmed]
    D -.future.-> H2[Publish to broker<br/>RabbitMQ / Azure Service Bus / Kafka]
```

- **Why an outbox:** publishing directly to a broker after `SaveChanges` can lose events (a crash between the commit and the publish) or publish events for changes that were rolled back. Writing the event in the **same transaction** as the state change removes both failure modes.
- `OrderManagementDbContext.SaveChangesAsync` collects the domain events raised by aggregates and stores them as `OutboxMessage` rows. Handlers never publish manually.
- The **processor** runs each message in its own unit of work. A handler's changes and the message's `ProcessedAt` mark are saved together in one transaction. On failure, `Attempts` and `LastError` are recorded and the message is retried. After `MaxAttempts` it stays in the table as a dead letter.
- **Delivery is at-least-once, so handlers are idempotent.** For example, `ProcessOrderOnOrderCreated` only confirms a `Pending` order, so a late or duplicated `OrderCreated` for a cancelled order does nothing.
- State changes made by handlers raise events too (`OrderConfirmed`), which go back into the outbox, so workflows chain naturally.
- Today, dispatch happens in-process. Moving to a real broker means adding one handler that publishes to it, or replacing the dispatcher with MassTransit or NServiceBus. The domain and use cases stay unchanged.

## Security

- **Authentication**: every endpoint except `/health` requires the `X-Api-Key` header. A fallback authorization policy makes this secure by default, so a new endpoint is protected unless it opts out. Keys come from configuration or secrets and are compared in constant time.
- **Rate limiting**: a fixed window per client returns `429` when exceeded.
- **Input validation**: lengths, allowed characters, quantity ranges and item counts are checked before any database work. EF Core parameterizes every query, so there is no SQL injection risk.
- **No mass assignment**: request DTOs expose only `customerId`, `productId` and `quantity`. Prices, totals and status are never accepted from the client.
- **Non-enumerable ids**: order ids are UUIDs, so other orders cannot be found by incrementing a number.
- **No information leakage**: generic `500` responses, and problem details without stack traces.
- **Container** runs as a non-root user.

The limits of the API-key approach (no per-customer authorization) are covered in [decisions-and-tradeoffs.md](decisions-and-tradeoffs.md).
