# Order Management API

A RESTful Web API for creating, retrieving, listing and cancelling orders, built with **ASP.NET Core 10**, **EF Core 10** and **PostgreSQL**.

Highlights:

- **Backend-calculated totals**: clients send product ids and quantities only. Prices come from the catalog and are copied onto each order line.
- **Stock that cannot be oversold**: stock is reserved with an atomic conditional `UPDATE`, in the same transaction as the order insert.
- **Idempotent order creation** through an `Idempotency-Key` header, enforced by a unique index, so it also holds under concurrent retries.
- **Asynchronous processing** with a **transactional outbox** and a background processor (at-least-once delivery, idempotent handlers).
- **Clean Architecture** (Domain / Application / Infrastructure / API) with a lightweight **CQRS** split.
- **Security**: API-key authentication, rate limiting, RFC 9457 problem details, and no internal error details in responses.
- **62 automated tests**: 43 unit tests and 19 integration tests that run the full HTTP pipeline against a real relational database.

More documentation:

| Document | Contents |
|---|---|
| [docs/architecture.md](docs/architecture.md) | Layers, request flows, CQRS, transactions, async processing |
| [docs/database.md](docs/database.md) | Schema, ER diagram, indexes, constraints, concurrency |
| [docs/api.md](docs/api.md) | Endpoints, examples, status codes, error format |
| [docs/decisions-and-tradeoffs.md](docs/decisions-and-tradeoffs.md) | Assumptions, trade-offs, what is not done |
| [docs/schema.sql](docs/schema.sql) | SQL generated from the EF Core migration |

---

## Running locally

### Option A: Docker (API + PostgreSQL)

```bash
docker compose up --build
```

- Swagger UI: http://localhost:8080/swagger
- API key: `dev-api-key-change-me` (header `X-Api-Key`)
- Migrations and seed data are applied on startup.

### Option B: .NET SDK + PostgreSQL

Prerequisites: [.NET SDK 10](https://dotnet.microsoft.com/download) and PostgreSQL 14 or later.

```bash
# 1. Start PostgreSQL (or use an existing instance; see the connection string below)
docker compose up -d postgres

# 2. Run the API (Development applies the migrations automatically)
dotnet run --project src/OrderManagement.Api
```

- Swagger UI: http://localhost:5119/swagger. Click **Authorize** and enter `dev-api-key-change-me`.
- [`src/OrderManagement.Api/OrderManagement.Api.http`](src/OrderManagement.Api/OrderManagement.Api.http) has ready-to-run requests for VS Code, Rider or Visual Studio.

To apply migrations manually instead:

```bash
dotnet tool restore
dotnet ef database update -p src/OrderManagement.Infrastructure -s src/OrderManagement.Api
```

### Quick try (curl)

```bash
curl -s http://localhost:5119/api/products -H "X-Api-Key: dev-api-key-change-me"

curl -i -X POST http://localhost:5119/api/orders \
  -H "X-Api-Key: dev-api-key-change-me" \
  -H "Idempotency-Key: $(uuidgen)" \
  -H "Content-Type: application/json" \
  -d '{"customerId":"CUST-1001","items":[{"productId":"PROD-001","quantity":2},{"productId":"PROD-002","quantity":1}]}'
```

Seeded catalog: `PROD-001` and `PROD-002` cost 50.00 (100 units each), `PROD-003` costs 129.90 (25 units), `PROD-004` costs 899.00 (5 units), and `PROD-005` costs 75.50 and is out of stock.

---

## Configuration

Every setting can be overridden with environment variables (`Section__Key`) or user secrets.

| Setting | Default | Description |
|---|---|---|
| `ConnectionStrings:OrderManagement` | (local value in Development only) | PostgreSQL connection string |
| `Authentication:ApiKeys` | `[]` (Development: `dev-api-key-change-me`) | Accepted API keys. With no keys configured, every request is rejected. |
| `Database:ApplyMigrationsOnStartup` | `false` (Development: `true`) | Run EF Core migrations on startup |
| `Outbox:Enabled` | `true` | Run the background outbox processor |
| `Outbox:PollingInterval` | `00:00:05` | How often the outbox is polled |
| `Outbox:BatchSize` / `Outbox:MaxAttempts` | `20` / `5` | Batch size; failed attempts before a message is left as a dead letter |
| `RateLimiting:PermitLimit` / `RateLimiting:WindowSeconds` | `100` / `60` | Fixed-window limit per client |
| `Swagger:Enabled` | `true` in Development | Expose `/swagger` |

---

## Tests

```bash
dotnet test
```

- **Unit tests** (`tests/OrderManagement.UnitTests`) cover the domain rules (totals, rounding, the status machine and which statuses can be cancelled) and the use-case handlers with mocked ports: validation, unknown products, stock checks, rollback when an atomic reservation fails, idempotent replay, a key reused with a different payload, losing a concurrent duplicate race, idempotent cancellation, concurrency conflicts, paging rules, and the async confirmation handler.
- **Integration tests** (`tests/OrderManagement.IntegrationTests`) run the full API through `WebApplicationFactory`, with authentication, model binding, controllers, EF Core and transactions, against an in-memory SQLite database. They cover every endpoint, status codes and problem-details bodies, stock reservation and release, duplicate prevention, pagination, outbox processing end to end, API-key enforcement, and the generated OpenAPI document.

SQLite is used so the tests run anywhere without Docker. The PostgreSQL-specific behaviour (row locks under real concurrency) is described in [decisions-and-tradeoffs.md](docs/decisions-and-tradeoffs.md#testing).

---

## Project structure

```
src/
  OrderManagement.Domain/          Entities, business rules, domain events. No dependencies.
  OrderManagement.Application/     Use cases (commands/queries), ports (interfaces), validation, DTOs.
  OrderManagement.Infrastructure/  EF Core (PostgreSQL), repositories, read queries, outbox, migrations.
  OrderManagement.Api/             Controllers, auth, error handling, rate limiting, Swagger, composition root.
tests/
  OrderManagement.UnitTests/
  OrderManagement.IntegrationTests/
docs/
```
