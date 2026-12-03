# API documentation

The interactive OpenAPI/Swagger documentation is served at `/swagger` (document at `/swagger/v1/swagger.json`).

All endpoints except `/health` require the header `X-Api-Key: <key>`.

| Method | Endpoint | Description | Success |
|---|---|---|---|
| POST | `/api/orders` | Create an order (requires `Idempotency-Key`) | `201` (or `200` on replay) |
| GET | `/api/orders/{id}` | Get an order | `200` |
| GET | `/api/orders?customerId=...&page=1&pageSize=20` | List a customer's orders, newest first | `200` |
| POST | `/api/orders/{id}/cancel` | Cancel an order | `200` |
| GET | `/api/products` | Catalog with prices and stock (helper) | `200` |
| GET | `/health` | Liveness and database check (anonymous) | `200` |

## Create an order

```http
POST /api/orders
X-Api-Key: dev-api-key-change-me
Idempotency-Key: 6f1c2b7e-0d1a-4d8e-9a55-2f0d5b1c7a10
Content-Type: application/json

{
  "customerId": "CUST-1001",
  "items": [
    { "productId": "PROD-001", "quantity": 2 },
    { "productId": "PROD-002", "quantity": 1 }
  ]
}
```

```http
HTTP/1.1 201 Created
Location: /api/orders/019ac5d2-7c40-7a3e-9f4b-3c2d1e0f9a8b

{
  "id": "019ac5d2-7c40-7a3e-9f4b-3c2d1e0f9a8b",
  "customerId": "CUST-1001",
  "status": "Pending",
  "totalAmount": 150.00,
  "createdAt": "2026-11-27T14:00:00Z",
  "updatedAt": null,
  "items": [
    { "productId": "PROD-001", "quantity": 2, "unitPrice": 50.00, "subtotal": 100.00 },
    { "productId": "PROD-002", "quantity": 1, "unitPrice": 50.00, "subtotal": 50.00 }
  ]
}
```

Rules:

- `customerId` is required: at most 64 characters, using letters, digits, `-` and `_`.
- `items` must contain 1 to 50 items. Each quantity must be between 1 and 1000. Repeated products are merged into one line.
- `Idempotency-Key` is required, at most 100 characters (a UUID is recommended). Keys are scoped per customer.
  - Same key and same payload: `200 OK` with the **original** order and the header `Idempotent-Replayed: true`. Stock is not reserved again.
  - Same key with a different payload: `422`, code `order.idempotency_key_reused`.
- Prices and totals are always calculated by the server.
- The order starts as `Pending` and is moved to `Confirmed` asynchronously, within a few seconds, by the outbox processor.

| Status | When | `code` |
|---|---|---|
| 400 | Validation failed or missing `Idempotency-Key` | `request.validation_failed` |
| 400 | Malformed JSON body (standard ASP.NET Core validation problem) | none |
| 409 | Not enough stock (`errors.productIds` lists the products) | `order.insufficient_stock` |
| 422 | Unknown product (`errors.productIds` lists them) | `order.products_not_found` |
| 422 | Idempotency key reused with a different payload | `order.idempotency_key_reused` |

## Get an order

`GET /api/orders/{id}` returns `200` with the same body as above, or `404` (`order.not_found`).

## List a customer's orders

`GET /api/orders?customerId=CUST-1001&page=1&pageSize=20`

```json
{
  "items": [
    {
      "id": "019ac5d2-7c40-7a3e-9f4b-3c2d1e0f9a8b",
      "customerId": "CUST-1001",
      "status": "Confirmed",
      "totalAmount": 150.00,
      "itemCount": 2,
      "createdAt": "2026-11-27T14:00:00Z"
    }
  ],
  "page": 1,
  "pageSize": 20,
  "totalCount": 1,
  "totalPages": 1
}
```

`customerId` is required. `page` must be 1 or greater (default 1). `pageSize` must be between 1 and 100 (default 20). Invalid values return `400`.

## Cancel an order

`POST /api/orders/{id}/cancel` returns `200` with the order in `Cancelled` status, and the reserved stock is returned.

| Current status | Result |
|---|---|
| `Pending`, `Confirmed` | `200`, the order is cancelled |
| `Cancelled` | `200`, no change (idempotent) |
| `Shipped`, `Delivered` | `409`, code `order.not_cancellable` |
| Changed concurrently | `409`, code `request.concurrency_conflict` (retry) |
| Not found | `404`, code `order.not_found` |

## Errors

Errors use [RFC 9457 Problem Details](https://www.rfc-editor.org/rfc/rfc9457) (`application/problem+json`):

```json
{
  "type": "https://httpstatuses.io/409",
  "title": "Conflict",
  "status": 409,
  "detail": "There is not enough stock for one or more products.",
  "instance": "/api/orders",
  "code": "order.insufficient_stock",
  "errors": { "productIds": ["PROD-004"] },
  "traceId": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01"
}
```

- `code` is a stable identifier for client logic. `detail` is human-readable.
- Validation errors (`400`) list the failing fields in `errors`.
- Unexpected errors return `500` with a generic message and a `traceId` to correlate with the server logs. Internal details are never included.
- Other statuses: `401` (missing or invalid API key) and `429` (rate limit exceeded).
