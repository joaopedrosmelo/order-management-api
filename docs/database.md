# Database design

PostgreSQL, managed with EF Core migrations (`src/OrderManagement.Infrastructure/Persistence/Migrations`). The equivalent SQL is in [schema.sql](schema.sql).

```mermaid
erDiagram
    Products ||--o{ OrderItems : "referenced by"
    Orders ||--|{ OrderItems : contains
    Products {
        varchar(64) Id PK
        varchar(200) Name
        numeric UnitPrice "CHECK >= 0"
        int StockQuantity "CHECK >= 0"
    }
    Orders {
        uuid Id PK "UUID v7"
        varchar(64) CustomerId
        varchar(20) Status
        numeric TotalAmount "CHECK >= 0"
        timestamptz CreatedAt
        timestamptz UpdatedAt
        varchar(100) IdempotencyKey
        varchar(64) RequestHash
        int Version "concurrency token"
    }
    OrderItems {
        uuid OrderId PK, FK
        varchar(64) ProductId PK, FK
        int Quantity "CHECK > 0"
        numeric UnitPrice "price snapshot"
        numeric Subtotal
    }
    OutboxMessages {
        uuid Id PK
        varchar(200) Type
        text Content "JSON"
        timestamptz OccurredAt
        timestamptz ProcessedAt
        int Attempts
        varchar(2000) LastError
    }
```

## Tables

| Table | Notes |
|---|---|
| `Products` | Catalog and stock. Seeded with 5 demo products. |
| `Orders` | Aggregate root. `Status` is stored as text, which keeps the database readable and avoids silent breakage if the enum is reordered. |
| `OrderItems` | Composite PK `(OrderId, ProductId)`: one line per product (duplicate products in a request are merged). `UnitPrice` is a **snapshot**, so later catalog price changes never alter existing orders. |
| `OutboxMessages` | Domain events waiting for asynchronous dispatch. |

## Data integrity

- `CHECK` constraints for non-negative stock, prices and totals and for positive quantities. The database is the last line of defence even if application code is bypassed.
- Foreign keys: `OrderItems → Orders` (cascade delete) and `OrderItems → Products` (**restrict**: a product that was ordered cannot be deleted).
- Unique `(CustomerId, IdempotencyKey)`: duplicate orders are impossible, even under concurrent requests.
- Money uses `numeric(18,2)` (never floating point), rounded half away from zero.
- Timestamps use `timestamptz` and are always UTC.

## Indexes and query performance

| Index | Serves |
|---|---|
| `PK_Orders (Id)` | `GET /api/orders/{id}`, cancel |
| `IX_Orders_CustomerId_CreatedAt (CustomerId, CreatedAt DESC)` | `GET /api/orders?customerId=` with filter, ordering and `LIMIT/OFFSET` in a single index range scan, and the `COUNT` |
| `IX_Orders_CustomerId_IdempotencyKey` (unique) | Idempotency lookup and guarantee |
| `PK_OrderItems (OrderId, ProductId)` | Loading the items of an order (leading column `OrderId`) |
| `IX_OrderItems_ProductId` | The FK to `Products` (avoids scans when checking the restrict rule) |
| `IX_OutboxMessages_Pending (OccurredAt) WHERE ProcessedAt IS NULL` | **Partial** index: the processor scans only pending messages, so the index stays small as the table grows |

UUID **v7** primary keys are time-ordered. They insert at the end of the B-tree, like a sequence, unlike random UUID v4 keys, which fragment the index.

Other choices:

- Read queries use `AsNoTracking` and project to DTOs, selecting only the columns needed.
- The list endpoint returns summaries with an item count, not full item lists (no N+1, small payloads), and `pageSize` is capped at 100.
- Stock updates are single-statement `UPDATE`s. There is no read-modify-write round trip and no long-held lock.

## Concurrency

| Scenario | Mechanism |
|---|---|
| Two orders compete for the last units | Conditional `UPDATE ... WHERE StockQuantity >= @q`. The row lock serializes them, and the loser gets `409`. |
| Two orders lock the same products | Lines are updated in product id order, so locks are always taken in the same order (no deadlocks). |
| The same order is created twice concurrently | Unique index. The loser rolls back and returns the winner's order. |
| Cancel races with the async confirmation | Optimistic concurrency (`Version`). One wins; the other rolls back (the API returns `409`, and the outbox message is retried and then sees `Cancelled`). |

The isolation level is PostgreSQL's default, *Read Committed*, which is enough because every invariant is enforced by atomic statements, constraints or the version check, not by reads.
