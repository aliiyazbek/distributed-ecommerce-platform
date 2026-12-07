# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project context

University course project (Internet Applications, Damascus University, 2026): a small distributed e-commerce platform. The point is security, performance, scalability and observability, not feature count or UI polish. Work is tracked as six numbered "Requirements" (1 API design & security, 2 gRPC between services, 3 performance & caching, 4 async/real-time, 5 scaling & load balancing, 6 monitoring). Code comments often tag which requirement a piece belongs to. README and `docs/` are in Arabic.

Workflow: `main` is protected. Work goes on a feature branch (e.g. `feature/auth`) and is merged through a reviewed PR.

## Running locally

Four processes plus infrastructure:

```bash
docker compose up -d                         # postgres:5432 (primary), postgres-replica:5433 (read replica), redis:6379, rabbitmq (5672 AMQP / 15672 UI, ecommerce/ecommerce_password), mailpit (8025 UI / 1025 SMTP), pgadmin:5050
node inventory-service/server.js             # gRPC inventory service on :50051 (needs DB_* env vars, see below)
dotnet run --project src/Host                # ASP.NET API on http://localhost:5169 (Swagger at /swagger in Development)
dotnet run --project src/Workers/EmailWorker # email worker (Requirement 4): consumes order.created, sends via SMTP (Mailpit by default)
cd frontend/ecommerce-store && npm run dev   # Vite React store; proxies /api, /images and /hubs (WebSocket) to :5169
```

- `inventory-service` reads `DB_USER`, `DB_HOST`, `DB_NAME`, `DB_PASSWORD`, `DB_PORT` (and optional `GRPC_PORT`) via `dotenv` from a `.env` file (git-ignored). Use the same Postgres credentials as `docker-compose.yml`. It creates its own `inventory` schema on startup.
- EF Core migrations are **not** applied on startup. Apply each module's context explicitly, e.g.:
  `dotnet ef database update --project src/Modules/Products --startup-project src/Host --context ProductsDbContext`
  (contexts: `UsersDbContext`, `ProductsDbContext`, `OrdersDbContext`). Add migrations the same way with `dotnet ef migrations add <Name> ...`; each module owns its `Migrations/` folder.
- New users always register as Customer (RoleId 2). To get an Admin, update the DB: `UPDATE users."Users" SET "RoleId"=1 WHERE "Email"='...';`
- Disable the Redis cache for before/after benchmarks with the env var `Caching__Enabled=false`, and the read replica with `ReadReplica__Enabled=false` (all reads then go to the primary).
- The replica clones the primary on its first start (`docker/postgres/replica-entrypoint.sh`). To rebuild it from scratch: `docker compose rm -sf postgres-replica` then `docker volume rm distributed-ecommerce-platform_pgdata-replica` and `docker compose up -d`. Files under `docker/` must keep LF line endings (`.gitattributes`).

## Build, lint, test

```bash
dotnet build ECommercePlatform.slnx
cd frontend/ecommerce-store && npm run lint
cd frontend/ecommerce-store && npm test                                   # node:test, tests/*.test.mjs
cd frontend/ecommerce-store && node --test --test-name-pattern "<name>" tests/services.test.mjs   # single test
cd frontend/ecommerce-store && ADMIN_EMAIL=... ADMIN_PASSWORD=... npm run test:last-piece        # end-to-end smoke script against a running API
```

There is no .NET test project. Load testing is being moved to JMeter (no test plans in the repo yet); see `docs/performance-testing.md` for the caching design.

## Architecture

### Backend: modular monolith (.NET 10)

`src/Host` is the only executable. It wires everything in `Program.cs`: one primary Postgres connection string shared by three DbContexts (each with its own schema via `HasDefaultSchema` and its own `MigrationsAssembly`; Users is registered in `Program.cs`, Products and Orders register theirs in their module, together with a read-replica context), JWT bearer auth (HS256, `Jwt:Key`), API versioning, global `ProblemDetails` error handling (`Shared/GlobalExceptionHandler`), per-IP fixed-window rate limiting (`auth-limit` policy on login/register), security headers, static files (uploaded product images under `wwwroot/images`), Redis distributed cache, and MediatR scanning all loaded assemblies.

Each module in `src/Modules/{Users,Products,Orders,Notifications}` is a class library with the same layout: `Controllers`, `Contracts` (DTOs), `Entities`, `Interfaces`, `Services`, `Validators` (FluentValidation, auto-validation), `Persistence`, and an `XxxModuleExtensions.AddXxxModule()` registration method called from `Program.cs`.

Conventions that span modules:
- **Decorator pattern for cross-cutting concerns.** The concrete class (e.g. `ProductService`, `ProductRepository`) is registered as itself, and the interface resolves to a decorator wrapping it via a factory lambda (`Logging*Decorator` for services, `CachingProductRepositoryDecorator` for the Products repository). Add logging, caching and similar concerns as decorators in the module's `Decorators/` folder, not inside services.
- **Modules never reference each other.** They talk only through `src/Shared` contracts over MediatR: queries/commands (`Shared/Queries/GetProductsByIdsQuery`, handled in Products and sent from Orders) and integration events published with `IPublisher` (`ProductCreated`, `UserRegistered`, `OrderStatusChanged`), handled by `INotificationHandler`s (e.g. in Notifications).
- Controllers derive from `Shared.Controllers.BaseController` and route as `api/v{version:apiVersion}/[controller]` (except Users: `api/users`). Roles are `Admin` and `Customer` (`[Authorize(Roles = ...)]`).

### Inventory: separate Node.js gRPC service

Stock quantities do **not** live in the Products schema (they were migrated out). `inventory-service/server.js` owns the `inventory.stock` and `inventory.reservations` tables and implements `Protos/inventory.proto`: `CheckQuantity` (one product), `CheckQuantities` (batched stock for a whole list page), `ReserveItems` (all lines of an order in one transaction, all-or-nothing, rows locked in `product_id` order to avoid deadlocks; business failures come back as `Success=false` with `Shortages`/`MissingProductIds`, not as gRPC errors), `ReleaseOrder` (idempotent release of everything reserved for an order) and `InitializeStock`. Always use the batched RPCs for lists/orders; never call the inventory service once per item (N+1). The .NET side gets generated client stubs (`Grpc.Tools`, namespace `Modules.Orders.Integration.Protos`) and both Products and Orders register named gRPC clients pointing at `http://127.0.0.1:50051`. Products initializes stock on create and fetches live quantity on reads (one `CheckQuantities` call per list page); Orders makes one `ReserveItems` call per order and compensates with `ReleaseOrder` (also after a gRPC timeout, since the reservation may have committed). The order error message `Insufficient stock for '<name>'. Requested: X, Available: Y.` is parsed by the frontend (`parseStockError`), so keep that format. The proto file is the shared contract: changing it affects both the Node server (loaded at runtime) and the C# build.

### Caching (Requirement 3)

Caching is a decorator over the Products repository, not part of the service:

```
IProductService    → LoggingProductServiceDecorator    → ProductService (business logic + live stock via gRPC)
IProductRepository → CachingProductRepositoryDecorator → ProductRepository (EF Core)
```

`ProductsModuleExtensions` only registers the caching decorator when `Caching:Enabled` is true (bound to `ProductCacheOptions`), so the "caching off" baseline never touches Redis. The decorator is cache-aside over `IDistributedCache`: `product:{id}` (TTL 300s) and list pages under `products:list:{version}:{category}:{page}:{pageSize}` (TTL 60s). Every repository write commits first, then deletes the product key and bumps the list version (no key scanning). Available quantity is never cached; the repository only returns `Product` rows. On a Redis error the decorator falls back to the database and the singleton `Shared/Caching/CacheCircuitBreaker` skips Redis for `Caching:FailureCooldownSeconds` (30s); invalidation is still always attempted. The decorator records HIT/MISS/BYPASS in the scoped `Shared/Caching/CacheStatus`, and `Shared/Http/CacheStatusHeaderMiddleware` writes it as `X-Cache` (no header when nothing was looked up). `GetProductsByIdsQueryHandler` (used by Orders) reads the DB directly on purpose so order prices are never cached. GET product endpoints also use `[ETag]` (`Shared/Http/ETagFilter`): SHA-256 of the full body, `304` on matching `If-None-Match`, `Cache-Control: private, no-cache`. The product list rejects `page < 1`, `pageSize` outside 1–100 and `category` longer than 100 chars with 400.

### Read replica (Requirement 3)

`postgres-replica` (port 5433) is a hot standby kept in sync by PostgreSQL streaming replication (async) from `postgres`; the primary loads `docker/postgres/pg_hba.conf` to allow the `replicator` role. Products and Orders each have a read-only context (`ProductsReadDbContext`, `OrdersReadDbContext`: subclasses of the primary context pointed at `ConnectionStrings:ReadReplicaConnection`, no tracking, `SaveChanges` throws). Never use them for migrations.

Reads go through `Shared/Data/ReadRouter.ReadAsync(primary, replica, query, scopes)`. It uses the replica only when it is safe: replicas enabled, `ReplicaHealth` not in cooldown, and the replica has replayed (`pg_last_wal_replay_lsn()`) every write the reader must see. After each committed write, `WritePositionInterceptor` (attached to the primary contexts) stores `pg_current_wal_lsn()` in Redis (`ecommerce:rw:<scope>`, atomic max via Lua, TTL `ReadReplica:ConsistencyWindowSeconds`) under the writer's scope (`user:<id>`) plus module scopes (`products` for every catalog write, so nobody reads or caches a catalog older than the latest write). Anything uncertain (Redis down, position not recorded, replica error) sends reads to the primary. Writes and read-before-write (`IProductRepository.GetByIdForUpdateAsync`, `UpdateOrderStatusAsync`), Users (login, duplicate-email check), `GetProductsByIdsQueryHandler` (order prices) and inventory stock always use the primary. Responses carry `X-Db-Read: REPLICA|PRIMARY`. New read paths should go through `ReadRouter`; new write contexts need the interceptor.

### Async messaging (Requirement 4)

Order events go through a **transactional outbox**: `OrderService` adds an `OutboxMessage` (`Modules/Orders/Persistence/Outbox`) in the same `SaveChangesAsync` as the order change (`order.created` on create, `order.status-changed` only when the status really changes), then calls `OutboxSignal.Notify()`. `OutboxPublisher` (hosted service in the API) wakes on that signal or every 2 s, locks rows with `FOR UPDATE SKIP LOCKED`, publishes to the topic exchange `orders.events` with publisher confirms (`message_id` = outbox id, persistent, JSON camelCase), and deletes confirmed rows. Contracts and names live in `src/Shared/Messaging`; `RabbitMqTopology.DeclareAsync` declares the exchange and the email queues and is called by both the API and the worker so arguments always match (declare the queue before publishing, or RabbitMQ drops unroutable messages).

`src/Workers/EmailWorker` is a separate process: manual acks, prefetch 5, MailKit SMTP. Temporary failures are rejected to `email.order-created.retry` (10 s TTL, dead-letters back to `email.order-created`); attempts come from the `x-death` header; permanent failures or the 3rd failure are copied to `email.order-created.dlq` (confirmed) with `x-failure-reason` headers. Handled message ids are stored in `email."ProcessedMessages"` (worker-owned schema, own migrations: `dotnet ef database update --project src/Workers/EmailWorker --context EmailWorkerDbContext`). Delivery is at-least-once. SMTP settings: Mailpit in `appsettings.json`, Gmail via user-secrets; `Email__SimulateFailure=true` forces the retry -> DLQ path. The real-time side (SignalR) binds its own queue to `orders.events`.

Real-time channels live in `Modules/Notifications/Realtime`. `OrderEventsConsumer` (hosted service in the API) binds the durable queue `realtime.order-events` to `order.created` and `order.status-changed`, pushes through SignalR, then acks (bad JSON is rejected without requeue; a failed push is requeued once; it retries the RabbitMQ connection every 5 s). There are two hubs, and neither has methods. `/hubs/orders` (`OrdersHub`, `[Authorize(Roles = "Customer")]`) gets `OrderStatusChanged`, sent to the owner only with `Clients.User(userId)`. `/hubs/admin-orders` (`AdminOrdersHub`, `[Authorize(Roles = "Admin")]`) gets `OrderCreated` through `Clients.All`. Browsers can't set headers on WebSockets, so `Program.cs` reads `?access_token=` for `/hubs` paths only. `CloseOnAuthenticationExpiration` closes a connection when its JWT expires. Order statuses are `Pending, Approved, Shipped, Delivered, Cancelled` (stored as strings, so adding one needs no migration).

On the frontend, `src/services/realtime.js` uses `@microsoft/signalr` 10 (matching the server), reconnects forever, and reloads after a reconnect. `OrderDetails` subscribes only for customers and applies a push only when its `changedAt` is newer (`latestChange`/`applyStatusChange`, at-least-once safe). `OrdersList live` (All orders) prepends new orders without duplicates (`addNewOrder`/`withNewOrders`).

Running more than one API instance (Requirement 5) will need a SignalR backplane (e.g. Redis), because each event is consumed by one instance.

### Observability (Requirement 6)

Monitoring runs inside the same `docker compose`: `prometheus` (127.0.0.1:9090, scrapes every 5 s, rules in `docker/prometheus/alerts.yml`), `alertmanager` (127.0.0.1:9093, emails `ops@ecommerce.local` through Mailpit), `loki` + `alloy` (Alloy tails every container's stdout through `/var/run/docker.sock` and labels lines with the compose `service`), and `grafana` (127.0.0.1:3000, anonymous Viewer, `admin`/`admin`; datasources and the `ecommerce-overview` dashboard are provisioned from `docker/grafana/`, so edit the JSON file and `docker compose restart grafana`).

- **Metrics.** The API uses OpenTelemetry (`AddPrometheusExporter`, `/metrics` on each instance, built-in meters `Microsoft.AspNetCore.Hosting`, `Microsoft.AspNetCore.Http.Connections`, `System.Net.Http`, `System.Runtime`); the scrape endpoint and the SignalR hubs call `DisableHttpMetrics()` so they do not distort request counts and latency. The email worker has no Kestrel, so it uses `AddPrometheusHttpListener` on `Metrics:Host`/`Metrics:Port` (default `localhost:9464`; in compose each worker sets `Metrics__Host` to its own hostname, because the listener matches the Host header and rejects `*`) and records `email_worker_messages_total{result}` via `EmailMetrics.Record`. The inventory service serves `prom-client` metrics on `METRICS_PORT` (9464) with `grpc_server_handling_seconds{grpc_method,grpc_code}`; business rejections (`Success=false`) stay `OK`. Queue sizes come from RabbitMQ's built-in `rabbitmq_prometheus` plugin (`/metrics/detailed` on 15692). Nginx returns 404 for `/metrics`.
- **Alerts.** `ServiceDown` (`up == 0`), `QueueBacklog` (>20 ready messages in a non retry/DLQ queue), `HighErrorRate` (>5% API 5xx with >0.2 req/s), `InventoryErrors` (>5% non-OK gRPC); all `for: 30s`, with `send_resolved`.
- **Logs.** Every service writes one JSON object per line to stdout with `timestamp`, `level`, `service`, `instance`, `correlationId`, `message` plus structured properties. .NET uses `builder.Logging.AddRedactedJsonConsole(service)` (`Shared/Observability/JsonLogFormatter`), which clears every other logging provider; Node uses `pino` (`inventory-service/observability.js`); Nginx uses `log_format json`. Keep using message templates with named placeholders so values become fields.
- **Correlation ID.** `X-Correlation-ID` is accepted only if it matches `[A-Za-z0-9._-]{1,64}`, otherwise a new one is generated (Nginx `$request_id`, `Correlation.Begin` in .NET, `correlationIdOf` in Node). The API keeps it in an `AsyncLocal` (`Shared/Observability/Correlation`, started by `CorrelationIdMiddleware`, echoed in the response and in 500 ProblemDetails), `CorrelationIdHandler` adds it to every outgoing `HttpClient`/gRPC call, `OutboxMessage` stores it in the `CorrelationId` column (migration `AddOutboxCorrelationId`) and `OutboxPublisher` sends it as the AMQP `correlation_id`; consumers call `using var correlation = Correlation.Begin(delivery.BasicProperties.CorrelationId)` first. New background consumers must do the same.
- **Secrets.** Never log request bodies or query strings (Nginx logs `$uri`, the middleware logs `Path`). `SensitiveData` masks properties whose name contains password/token/secret/authorization/apikey/cookie/connectionstring/credential and redacts JWTs, `Bearer` tokens and `password=...` patterns in messages and exceptions; pino redacts the same names. EF Core and HttpClient logs are at Warning.
- Tests and proofs: `tests/test-6` (`stack-check`, `trace`, `secrets-check`, `alerts.mjs down|backlog|errors`, `load-run.mjs` with k6).

### Frontend (`frontend/ecommerce-store`)

React 19 + React Router 7 + Vite, plain JS/JSX with per-component CSS. All HTTP goes through `src/services/apiClient.js` (`request()`: attaches the bearer token from `session.js`, 8s timeout, throws `ApiError` with `status`/`fields`; `status 0` or `503` means unreachable; a 401 triggers the registered unauthorized handler). Domain logic lives in `src/services/*Service.js` and form helpers (`productForm.js`, `accountForm.js`) as pure functions so they can be unit-tested with `node:test` without a browser. Auth and cart state are React contexts in `src/context`; role-gated routes use `RequireRole`.
