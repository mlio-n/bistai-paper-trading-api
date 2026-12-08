# BISTAI Paper Trading & Double-Entry Ledger API

[![CI](https://github.com/mlio-n/bistai-paper-trading-api/actions/workflows/ci.yml/badge.svg)](https://github.com/mlio-n/bistai-paper-trading-api/actions/workflows/ci.yml)

A standalone .NET 10 microservice for the **BISTAI** ecosystem providing virtual `TRY` paper trading (e.g., `THYAO`, `ASELS`) backed by an immutable double-entry ledger, ACID concurrency guards, and idempotent mutating endpoints.

## Architecture Highlights

- **Pragmatic Layered Structure:** `Domain` (entities, enums, balanced-ledger invariants, domain exceptions), `Application` (`AccountService`, `TradingService`, `IdempotencyExecutor`, DTOs, `IAppDbContext`), `Infrastructure` (`AppDbContext`, EF Core PostgreSQL configurations, atomic SQL operations), and `Api` (controllers, Swagger/OpenAPI, `GlobalExceptionHandler` returning RFC 7807 `ProblemDetails`).
- **Balanced Double-Entry Ledger:** Every monetary amount uses `decimal` mapped to PostgreSQL `numeric(18,4)`. Each deposit, buy, and sell creates an immutable `LedgerTransaction` header and balanced `LedgerEntries` (debits equal credits in `TRY`) against a seeded `SYSTEM_CLEARING` counterparty account (`00000000-0000-0000-0000-000000000001`).
- **Concurrency & ACID Safety:** Mutating operations run inside PostgreSQL `READ COMMITTED` transactions using atomic conditional SQL updates (`WHERE cash_balance >= @amount` / `WHERE quantity >= @qty`), `INSERT ... ON CONFLICT DO UPDATE` position upserts, database `CHECK` constraints, and `xmin` optimistic concurrency tokens.
- **Idempotency:** `POST /api/accounts/{accountId}/deposit`, `POST /api/orders/buy`, and `POST /api/orders/sell` require an `Idempotency-Key` header. Keys are scoped by `(account_id, operation, key)` with a SHA-256 request payload hash stored in the same transaction. Identical retries return the stored response; payload mismatches return `409 Conflict`.
- **Portfolio P&L & Ledger Filtering:** Realized P&L is computed atomically on sell orders (`(sell_price - average_cost) * qty`), while `GET /api/accounts/{id}/portfolio` calculates mark-to-market unrealized P&L and total equity. `GET /api/accounts/{id}/ledger` supports pagination and filtering by `type`, `symbol`, `from`, and `to`.
- **API Key Auth, Ownership Isolation & Rate Limiting:** All `/api/*` endpoints require an `X-Api-Key` header mapped to an `OwnerId`, enforce per-owner account isolation (`403 Forbidden`), and apply fixed-window rate limiting (`429 Too Many Requests`).
- **Observability (Serilog + Correlation ID):** Structured JSON console logging via `Serilog.AspNetCore` with `X-Correlation-Id` header propagation (`LogContext` + response headers + `ProblemDetails.correlationId`).
- **Market Price Provider & Limit Order Simulation:** `IMarketPriceProvider` (`SimulatedBistPriceProvider`) supplies default BIST prices (`THYAO`, `ASELS`, `TUPRS`, `GARAN`, `AKBNK`, `EREGL`) for automatic portfolio valuation and pending limit order matching (`Pending` → `Filled` / `Cancelled`).

## Data Flow Overview

```
Client (BISTAI Android)  [Headers: X-Api-Key, X-Correlation-Id]
  │
  ├─► POST   /api/accounts                     ──► Creates User TradingAccount (+ initial Deposit ledger tx)
  ├─► POST   /api/accounts/{id}/deposit        ──► Idempotent TRY credit (Debit SYSTEM_CLEARING, Credit User)
  ├─► POST   /api/orders/buy                   ──► Idempotent atomic cash debit + position upsert + balanced ledger tx
  ├─► POST   /api/orders/sell                  ──► Idempotent atomic share debit + realized P&L + cash credit + ledger tx
  ├─► POST   /api/orders/limit                 ──► Idempotent pending BUY/SELL limit order creation
  ├─► GET    /api/accounts/{id}/orders/limit   ──► Lists pending, filled, or cancelled limit orders
  ├─► DELETE /api/orders/limit/{orderId}       ──► Cancels a pending limit order
  ├─► POST   /api/orders/limit/match           ──► Evaluates pending limit orders against IMarketPriceProvider
  ├─► GET/POST /api/market/prices              ──► Reads or updates simulated BIST share prices
  ├─► GET    /api/accounts/{id}                ──► Current TRY cash balance + active stock positions
  ├─► GET    /api/accounts/{id}/portfolio      ──► Portfolio equity, realized P&L & mark-to-market unrealized P&L
  └─► GET    /api/accounts/{id}/ledger         ──► Paginated & filtered immutable ledger transactions
```

## Authentication, Ownership & Rate Limiting

- **API Keys (`X-Api-Key`):** Configure keys under `Security:ApiKeys` in `appsettings.json` or environment variables. Default development keys:
  - `dev-bistai-trader-key` (`OwnerId: trader-1`)
  - `dev-bistai-trader2-key` (`OwnerId: trader-2`)
- **Ownership Isolation:** Accounts are bound to the caller's `OwnerId`. Accessing or trading on another owner's account returns `403 Forbidden`.
- **Rate Limiting:** Fixed-window rate limits partitioned by `OwnerId` (`60 req/min` for `/api/accounts`, `30 req/min` for `/api/orders` by default; configurable via `RateLimiting:*`). Exceeded requests return `429 Too Many Requests` (`ProblemDetails`) with a `Retry-After` header.

## Portfolio P&L & Ledger Querying

- **Portfolio Summary:** `GET /api/accounts/{accountId}/portfolio?prices=THYAO:275.50,ASELS:92.00`
  - Optional `prices` query supplies mark-to-market overrides (`PriceSource: "Provided"`). Without overrides, prices are resolved automatically from `IMarketPriceProvider` (`PriceSource: "MarketProvider"`), falling back to `AverageCost` (`PriceSource: "AverageCost"`).
  - Returns `cashBalance`, `totalInvestedCost`, `totalMarketValue`, `totalEquity`, `totalRealizedPnl` (including closed positions), `totalUnrealizedPnl`, and `totalUnrealizedPnlPercent`.
- **Ledger Pagination & Filters:** `GET /api/accounts/{accountId}/ledger?page=1&pageSize=20&type=Buy&symbol=THYAO&from=2026-01-01T00:00:00Z&to=2026-12-31T23:59:59Z`
  - `page` (>= 1, default `1`), `pageSize` (`1..100`, default `20`), `type` (`Deposit` | `Buy` | `Sell`), `symbol`, `from`, `to`.

## Market Prices, Limit Orders & Observability

- **Simulated Market Prices:** `SimulatedBistPriceProvider` seeds `THYAO`, `ASELS`, `TUPRS`, `GARAN`, `AKBNK`, and `EREGL` in memory. Use `GET /api/market/prices` and `POST /api/market/prices` (`{"symbol":"EREGL","price":47.50}`) to inspect or adjust prices.
- **Limit Order Lifecycle:**
  - `POST /api/orders/limit` (requires `Idempotency-Key`) creates a `Pending` limit order (`Side`: `Buy` | `Sell`).
  - `POST /api/orders/limit/match` evaluates pending orders (`Buy`: `market <= limit`; `Sell`: `market >= limit`) and executes triggered orders atomically through `TradingService` into the double-entry ledger. Orders failing due to insufficient cash/shares stay `Pending` with `failureReason` recorded.
  - `GET /api/accounts/{accountId}/orders/limit?status=Pending` lists orders; `DELETE /api/orders/limit/{orderId}` cancels a pending order.
- **Correlation ID & Structured Logging:** Requests accept or generate `X-Correlation-Id`, echo it in response headers and `ProblemDetails.correlationId`, and enrich all Serilog JSON log entries with `CorrelationId` and domain properties (`AccountId`, `OrderId`, `TransactionId`).

## Health Checks

- `GET /health` — Liveness probe returning `200 OK` (`{"status":"Healthy","checks":[]}`) when the API process is responsive.
- `GET /health/ready` — Readiness probe verifying PostgreSQL connectivity (`SELECT 1`) and returning `200 OK` when ready or `503 Service Unavailable` if the database is unreachable.

## One-Click Demo (Windows)

Double-click [`start-demo.bat`](start-demo.bat) (or run `.\start-demo.bat` in PowerShell/CMD) to launch the demo automatically:

1. Verifies that Docker Desktop is running.
2. Starts the PostgreSQL container (`docker compose up -d postgres`) and waits until it is healthy.
3. Applies pending EF Core migrations (`dotnet ef database update`, falling back to `Database__AutoMigrate=true` if `dotnet-ef` is not installed).
4. Starts the API (`http://localhost:5245`) and opens Swagger UI (`http://localhost:5245/swagger`) in your default browser.

## Quick Start (Docker Compose)

1. Copy `.env.example` to `.env` if you want to customize ports or credentials:
   ```bash
   cp .env.example .env
   ```
2. Start PostgreSQL and the API:
   ```bash
   docker compose up --build
   ```
3. Open Swagger UI at `http://localhost:8080/swagger`, check liveness at `http://localhost:8080/health`, or check PostgreSQL readiness at `http://localhost:8080/health/ready`.

## Local Development & Migrations

Start only PostgreSQL:
```bash
docker compose up -d postgres
```

Create/apply EF Core migrations:
```bash
dotnet ef migrations add InitialCreate -p src/BistaiPaperTrading.Infrastructure -s src/BistaiPaperTrading.Api
dotnet ef database update -p src/BistaiPaperTrading.Infrastructure -s src/BistaiPaperTrading.Api
```

Run integration tests against PostgreSQL:
```bash
dotnet test
```
