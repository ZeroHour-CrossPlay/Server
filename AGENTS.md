# AGENTS.md

## What this repo is

Single-project .NET 10 ASP.NET Core service (`GenOnlineService`) replacing the legacy GameSpy backend for *Command & Conquer: Generals* and *Zero Hour* (GeneralsOnline / NGMP). Provides REST endpoints, WebSockets, player stats, matchmaking, custom lobbies, native ELO, and TURN relay coordination backed by MariaDB/MySQL, with optional S3/R2 match uploads, MaxMind GeoLite2 lookups, Discord bot integration, and external leaderboard sync.

## Build, Run & CI

```bash
# Build Debug
dotnet build GenOnlineService/GenOnlineService.csproj

# Build Release (Must be clean — Release enforces TreatWarningsAsErrors=True)
dotnet build GenOnlineService/GenOnlineService.csproj -c Release

# Run locally
# CRITICAL: Working directory MUST be GenOnlineService/ so relative paths to data/ resolve correctly:
cd GenOnlineService && dotnet run
```

### Build & Verification Rules
- **No Test Suite**: `dotnet test` in CI runs against the web project and passes vacuously. Verification is clean compilation in both Debug and Release configurations.
- **Compiler Warnings**: `<WarningLevel>0</WarningLevel>` is configured, and `<WarningsNotAsErrors>` ignores `NU1901;NU1902;NU1903;NU1904`, but `<TreatWarningsAsErrors>True</TreatWarningsAsErrors>` is enforced on all Release builds.
- **Solution Platforms**: Restricted to `x64` and `ARM64` in `GenServices.sln` and `GenOnlineService.csproj`.
- **Docker**: Multi-stage `Dockerfile` (`.NET 10` Alpine) publishes Release and exposes port `8001`. Local `GenOnlineService/appsettings.json` Kestrel defaults are `https://0.0.0.0:9000` and `http://0.0.0.0:9001`.
- **CI Matrix**: GitHub Actions workflows (`.github/workflows/{Linux,Linux-MUSL,MacOS,Windows}.yml`) build Debug and Release for `x64` and `arm64`.
- **CWD Sensitivity**: `data/*`, `Exceptions/`, `crcfiles/`, and `runserver.sh` are resolved relative to the process working directory. Running `dotnet run` from the repo root breaks file-backed endpoints.

## Startup Hard Requirements (Fails Boot If Unmet)

1. **Database Schema**: Must be imported manually from `GenOnlineService/Database_Structure/structure.sql`. **No Entity Framework migrations exist or are expected.**
2. **Reachable MariaDB/MySQL**: `ServerVersion.AutoDetect`, `DailyStatsManager.LoadFromDB`, and `TokenRevocationManager.Initialize` execute before `app.Run()`. At startup the server waits up to 3 minutes for the database.
3. **Database Configuration**: Required keys under `Database:*` in `appsettings.json` are `db_host`, `db_port`, `db_name`, `db_username`, and `db_password`. Pool and timeout keys (`db_connect_timeout`, `db_command_timeout`, `db_min_poolsize`, `db_max_poolsize`, `db_use_pooling`, `db_conn_reset`) fall back to defaults when absent (`Program.InitializeDatabase`).
4. **JWT Signing Key**: `JwtSettings:Key` must be at least 32 UTF-8 bytes and must not contain `TODO` (`Program.ValidateSigningKey`).
5. **Sentry Configuration**: `Sentry:enabled` and `Sentry:dsn` keys must exist (`dsn` may be an empty string).
6. **TLS & Kestrel**: `Core:use_os_cert_store` must be valid (if `false`, `Core:cert_pem_path` and `Core:cert_key_path` are required), and `Kestrel:Endpoints:HTTPS:Url` must be configured.
7. **Optional / Gracefully Degrading**: `data/GeoLite2-City.mmdb` (gitignored `.mmdb`), `Discord:enable_discord`, `MatchData:upload_match_data` (S3/R2), `ExternalLeaderboards:*`, and `TURN:*`.

### Security & Configuration Rules

> [!CAUTION]
> **Never commit sensitive credentials in `GenOnlineService/appsettings.json`!**
> `GenOnlineService/appsettings.json` is tracked by Git and must exclusively contain development fallbacks, empty strings, or `null` placeholders (especially for `Database:db_password`, `JwtSettings:Key`, `API:keys`, `API:webserver_key`, and S3/R2 credentials in `MatchData:s3_access_key` / `MatchData:s3_secret_key`).
>
> Production secrets live strictly in an external host configuration mounted into the container at runtime. Never commit production configuration to this repository.

## Architecture & Subsystems

```text
GenOnlineService/
├── Program.cs                     # Entry: Kestrel, JwtOrBasic auth, policies, CORS, compression, rate limiter, background timers, IPHelpers, SecretComparer, APIKeyHelpers
├── Constants.cs                   # Thread-safe session/presence ConcurrentDictionaries, WS protocol enums & DTOs, WebSocketManager, TURNCredentialManager (Cloudflare Calls), S3CredentialManager
├── LobbyManager.cs                # Singleton: custom lobbies, match lifecycle, roster & platform/continent tags ([WIN], [MAC], [LNX]), ProcessLobbiesNeedingDestroyed
├── MatchmakingManager.cs          # Static: QuickMatch / Ranked queues, ELO expansion, automated match creation
├── ELO.cs                         # Native ELO rating calculation (Elo, EloConfig, EloData)
├── ExternalLeaderboardsClient.cs  # Optional external leaderboards/ELO HTTP client (shared HttpClient/SocketsHttpHandler + Polly)
├── TokenRevocation.cs             # In-memory + DB-backed UserTokenState (tgen generation, single-use refresh jti rotation with grace window, ban cache)
├── LeaderboardManager.cs          # Static placeholder class (currently empty)
├── Discord.cs                     # Optional Discord.Net bot integration
├── CRC32Calculator.cs             # CRC32 helper
├── Controllers/
│   ├── CheckLogin/                # POST check endpoint polled by game client during web login
│   ├── ConnectionOutcome/         # POST P2P connectivity outcomes
│   ├── Friends/                   # SocialController: friends, requests, blocked users
│   ├── GlobalStats/               # GET global/daily stats (including online player count)
│   ├── Lobbies/                   # GET/PUT lobby listing & creation
│   ├── Lobby/                     # Lobby CRUD, join/leave, POST Outcome (post-game), POST MatchProgress (mid-game telemetry)
│   ├── LoginCode/                 # Internal login code API (PendingLoginManager) called by generalsx-login
│   ├── LoginWithToken/            # [RefreshTokenEndpoint] login using rotating refresh token
│   ├── Matchmaking/               # PUT/POST Widen/DELETE/GET Playlists queue handlers
│   ├── MatchUpdate/               # API_MatchHistoryController mapped to .../MatchHistory (GET)
│   ├── MOTD/                      # GET message of the day
│   ├── Monitoring/                # Health/ops probes (ActiveUsers, BasicStats, Database, LoginWithToken, Uptime, VersionCheck, CheckLogin)
│   ├── OID/                       # OID and ProvideMWToken (middleware JWKS exchange)
│   ├── PlayerStats/               # GET/{userID}, POST Batch, PUT player stats
│   ├── RefreshToken/              # [RefreshTokenEndpoint] token refresh rotation
│   ├── Rooms/                     # GET chat rooms list
│   ├── ServiceConfig/             # ServiceConfigController and AnticheatConfigController
│   ├── User/                      # UsersController (Me, Active) and UserController (DELETE)
│   ├── VersionCheck/              # VersionCheck, VersionManifest, and legacy /cloud/env:prod/VersionCheck
│   └── WebSocket/                 # Real-time game lobby & presence channel (/ws) + optional GeoLite2 lookup
├── Database/                      # AppDbContext (AddPooledDbContextFactory, NoTracking) and Database.*.cs (includes DailyStatsManager)
├── Database_Structure/
│   └── structure.sql              # Canonical MariaDB/MySQL schema (19 tables; manual import)
└── data/                          # Runtime files (motd.txt, rooms.json, patchdata.json, serviceconfig.json, uptimerobot_iplist.txt, optional GeoLite2-City.mmdb)
```

### Key Cross-Cutting Patterns
- **Authentication & Authorization**: `JwtOrBasic` policy scheme selects HS256 JWT Bearer or Basic Auth (`Monitor` role). JWTs split into short-lived **Session** tokens (`JwtSettings:ExpiresInMinutes_Session`, default 15 min) and single-use rotating **Refresh** tokens (`JwtSettings:ExpiresInMinutes_Refresh`, default 43200 min / 30 days) accepted only on `[RefreshTokenEndpoint]` controllers (`LoginWithToken`, `RefreshToken`). `AdditionalValidation` enforces `tgen` generation, refresh `jti`, ban status via `TokenRevocationManager`, and optional IP match (`JwtSettings:enforce_ip_match`). Internal/partner endpoints use `X-Api-Key` (`API:keys` PartnerKey via `SecretComparer.FixedTimeEquals`; `API:webserver_key` WebServerKey) and policies `MonitorOrApiKey` / `AnyClientOrMonitorOrApiKey`.
- **Background Timers (`Program.cs`)**: `5s` cleanup (`WebSocketManager.CheckForTimeouts`, `StatsTracker.Update`, `LobbyManager.Cleanup`, `PendingLoginManager.CleanupExpiredLogins`), `5ms` lobby/WS tick, separate `5ms` `ProcessLobbiesNeedingDestroyed` tick (so teardown never blocks the main tick), `1s` matchmaking tick, `1s` room member list tick, `60s` `DailyStatsManager.SaveToDB`, and `60s` `TokenRevocationManager.ReconcileBans`.
- **Client IP Resolution**: Always use `IPHelpers.GetClientIP(HttpContext)` (`CF-Connecting-IP` → `X-Real-IP` → `X-Forwarded-For` → `RemoteIpAddress`, normalized for IPv4-mapped IPv6 and loopback).
- **JSON Serialization**: `PropertyNamingPolicy = null` preserves exact C# property casing in responses.
- **Database Access**: `AddPooledDbContextFactory<AppDbContext>` registered with `QueryTrackingBehavior.NoTracking`. Static helpers obtain scoped factories via `ServiceLocator.Services.CreateScope()`.

## Operational Diagnostics & Testing

For live server operations, refer to the `generals-online-ops` skill.

### Critical Log Filtering Rule
> [!IMPORTANT]
> The game client polls `POST /env/{env}/contract/1/CheckLogin` every 1 second while waiting for OAuth login, and healthchecks poll `Monitoring`. When monitoring logs in production or staging, **always filter out `CheckLogin` and `Monitoring`** to prevent terminal flooding:
> ```bash
> docker compose logs -f --tail=100 gameserver | grep -vE 'Monitoring|CheckLogin'
> ```

### Diagnostic Curl Commands
```bash
# Test public VersionCheck (expects HTTP 200 with JSON payload)
curl -i -X POST https://online.generalsx.org/env/live/contract/1/VersionCheck

# Test authenticated MOTD (expects HTTP 401 Unauthorized without JWT)
curl -i https://online.generalsx.org/env/live/contract/1/MOTD

# Test WebSocket handshake
curl -i -N -H "Connection: Upgrade" -H "Upgrade: websocket" -H "Host: online.generalsx.org" \
  -H "Origin: https://online.generalsx.org" -H "Sec-WebSocket-Key: SGVsbG8sIHdvcmxkIQ==" \
  -H "Sec-WebSocket-Version: 13" https://online.generalsx.org/ws
```

### Diagnosing Matchmaking HTTP 500
`MatchmakingController.Put()` (`PUT /env/{env}/contract/1/matchmaking`) returns HTTP 500 if the client JSON payload is missing mandatory fields (`playlist`, `maps`, `exe_crc`, `ini_crc`, `anticheat_id`) or if the player does not have an active WebSocket session in `Constants.cs`.

## Conventions

- **Indentation**: Default to tabs across C# and project files (match surrounding style when making small edits in files that use spaces, such as `ExternalLeaderboardsClient.cs`).
- **License Header**: Source files carry the AGPL-3.0 header block — maintain it on all new or modified files.
- **Commit Messages**: Conventional Commits with scopes (`<type>(<scope>): <imperative description>`), e.g.:
  - `fix(lobby): prevent joins after deletion`
  - `feat(stats): include online player count in global stats`
  - `fix(matchdata): use reported outcomes for tie-break`

## Scoped Instruction Context Loading

Load the matching `.github/instructions/*.instructions.md` file when working in these areas:

| Instruction File | `applyTo` | Purpose |
|---|---|---|
| [.github/instructions/database.instructions.md](.github/instructions/database.instructions.md) | `GenOnlineService/Database/**,GenOnlineService/Database_Structure/**` | Manual `structure.sql` parity, pooled `AppDbContext` + `NoTracking`, MariaDB 11.4 SQL compatibility |
| [.github/instructions/controllers-and-protocol.instructions.md](.github/instructions/controllers-and-protocol.instructions.md) | `GenOnlineService/Controllers/**,GenOnlineService/Constants.cs,GenOnlineService/LobbyManager.cs,GenOnlineService/MatchmakingManager.cs` | Routes, raw JSON/casing contract, auth boundaries, GeoIP/IP resolution, WS/lobby concurrency, TURN cleanup |
