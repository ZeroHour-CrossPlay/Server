---
description: "Use when modifying database models, EF Core configurations, SQL queries, or Database_Structure/structure.sql in generalsx-server."
applyTo: "GenOnlineService/Database/**,GenOnlineService/Database_Structure/**"
---

# Database & Schema Instructions

- **Manual schema parity (no EF migrations)**: Every table, column, index, or type change in `GenOnlineService/Database/*.cs` and `AppDbContext` (`Database.cs`) MUST be mirrored in `GenOnlineService/Database_Structure/structure.sql`, and vice versa. Never introduce EF Core migrations.
- **Pooled `AppDbContext` + `NoTracking`**: `Program.InitializeDatabase` registers `AddPooledDbContextFactory<AppDbContext>` with `QueryTrackingBehavior.NoTracking`.
  - Create short-lived contexts per operation: `await using var db = await factory.CreateDbContextAsync();`
  - Do not allocate an `AppDbContext` on hot paths when the work can be short-circuited or served from in-memory state.
  - Because tracking is off by default, use explicit tracking (`.AsTracking()`), `.Update()`/`.Attach()`, or `ExecuteUpdateAsync`/`ExecuteDeleteAsync` for mutations.
- **MariaDB 11.4 compatibility**: Never use `LIMIT` inside `IN (...)` subqueries (raises `ERROR 1235 (42000)` in production MariaDB 11.4). Use direct queries with `ORDER BY ... DESC LIMIT N` or joins.
- **Connection pool & config keys**: Connection settings in `appsettings.json` use `Database:db_host`, `db_port`, `db_name`, `db_username`, `db_password`, plus optional `db_connect_timeout`, `db_command_timeout`, `db_min_poolsize`, `db_max_poolsize`, `db_use_pooling`, and `db_conn_reset`. Keep defaults intact when adding or touching pool logic.
- **Error handling**: Catch and log database exceptions without printing connection strings or credentials, and forward unexpected failures via `SentrySdk.CaptureException(ex)`.
