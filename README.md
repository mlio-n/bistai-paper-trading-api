# BISTAI Paper Trading & Double-Entry Ledger API

[![CI](https://github.com/mlio-n/bistai-paper-trading-api/actions/workflows/ci.yml/badge.svg)](https://github.com/mlio-n/bistai-paper-trading-api/actions/workflows/ci.yml)

A standalone .NET 10 microservice for the **BISTAI** ecosystem providing virtual `TRY` paper trading (e.g., `THYAO`, `ASELS`) backed by an immutable double-entry ledger, ACID concurrency guards, and idempotent mutating endpoints.

## Architecture Highlights

- **Pragmatic Layered Structure:** `Domain` (entities, enums, balanced-ledger invariants, domain exceptions), `Application` (`AccountService`, `TradingService`, `IdempotencyExecutor`, DTOs, `IAppDbContext`), `Infrastructure` (`AppDbContext`, EF Core PostgreSQL configurations, atomic SQL operations), and `Api` (controllers, Swagger/OpenAPI, `GlobalExceptionHandler` returning RFC 7807 `ProblemDetails`).
- **Balanced Double-Entry Ledger:** Every monetary amount uses `decimal` mapped to PostgreSQL `numeric(18,4)`. Each deposit, buy, and sell creates an immutable `LedgerTransaction` header and balanced `LedgerEntries` (debits equal credits in `TRY`) against a seeded `SYSTEM_CLEARING` counterparty account (`00000000-0000-0000-0000-000000000001`).
- **Concurrency & ACID Safety:** Mutating operations run inside PostgreSQL `READ COMMITTED` transactions using atomic conditional SQL updates (`WHERE cash_balance >= @amount` / `WHERE quantity >= @qty`), `INSERT ... ON CONFLICT DO UPDATE` position upserts, database `CHECK` constraints, and `xmin` optimistic concurrency tokens.
- **Idempotency:** `POST /api/accounts/{accountId}/deposit`, `POST /api/orders/buy`, and `POST /api/orders/sell` require an `Idempotency-Key` header. Keys are scoped by `(account_id, operation, key)` with a SHA-256 request payload hash stored in the same transaction. Identical retries return the stored response; payload mismatches return `409 Conflict`.

## Data Flow Overview

```
Client (BISTAI Android)
  │
  ├─► POST /api/accounts                  ──► Creates User TradingAccount (+ initial Deposit ledger tx)
  ├─► POST /api/accounts/{id}/deposit     ──► Idempotent TRY credit (Debit SYSTEM_CLEARING, Credit User)
  ├─► POST /api/orders/buy                ──► Idempotent atomic cash debit + position upsert + balanced ledger tx
  ├─► POST /api/orders/sell               ──► Idempotent atomic share debit + cash credit + balanced ledger tx
  ├─► GET  /api/accounts/{id}             ──► Current TRY cash balance + active stock positions
  └─► GET  /api/accounts/{id}/ledger      ──► Immutable ledger transactions & double-entry lines
```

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
