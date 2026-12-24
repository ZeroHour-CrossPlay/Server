# ZeroHour CrossPlay server

The online server for [ZeroHour CrossPlay](https://github.com/ZeroHour-CrossPlay/ZeroHour-CrossPlay): lobbies, chat, matchmaking, ratings and statistics. It is based on [GeneralsOnline Services](https://github.com/GeneralsOnlineDevelopmentTeam/Services) and is licensed under the AGPL-3.0 like the original.

What this version adds:

- A login page with Discord, built into the server (`/login`)
- A Docker Compose setup with the database
- Almost no load while nobody is online

## Run it with Docker

1. Copy `.env.example` to `.env` and fill it in.
2. `docker compose up -d --build`
3. Point a reverse proxy with HTTPS and WebSocket support at `127.0.0.1:8001`. It must set `X-Real-IP` itself and remove any `CF-Connecting-IP` and `X-Forwarded-For` header that visitors send.
4. Optional: put your own pages into `site/`. `site/index.html` becomes the home page, and the login page links to `site/privacy/` and `site/imprint/` when they exist.

The original README follows.

---

# Services
GeneralsOnline Game Services Code provides RESTful web services which act as a replacement and modernization of the GameSpy functionality found in the original release of Command & Conquer: Generals - Zero Hour

# Build Status: Windows
[![Windows (x64 + arm64)](https://github.com/GeneralsOnlineDevelopmentTeam/Services/actions/workflows/Windows.yml/badge.svg)](https://github.com/GeneralsOnlineDevelopmentTeam/Services/actions/workflows/Windows.yml)

# Build Status: Linux
[![Linux (x64 + arm64)](https://github.com/GeneralsOnlineDevelopmentTeam/Services/actions/workflows/Linux-MUSL.yml/badge.svg)](https://github.com/GeneralsOnlineDevelopmentTeam/Services/actions/workflows/Linux-MUSL.yml)
[![Linux MUSL (x64 + arm64)](https://github.com/GeneralsOnlineDevelopmentTeam/Services/actions/workflows/Linux.yml/badge.svg)](https://github.com/GeneralsOnlineDevelopmentTeam/Services/actions/workflows/Linux.yml)

# Build Status: MacOS
[![MacOS (x64 + arm64)](https://github.com/GeneralsOnlineDevelopmentTeam/Services/actions/workflows/MacOS.yml/badge.svg)](https://github.com/GeneralsOnlineDevelopmentTeam/Services/actions/workflows/MacOS.yml)

# Original Game Functionality Implemented
- Quick Match
- Custom Match
- Ladders
- Rooms & Chat
- Profiles
- Player Stats
- Friends / Buddies / Social System
- Global / Daily Stats
- Auto-update

# Required Dependencies
- Microsoft Visual Studio (2026 Community Edition recommended)
- MySQL/MariaDB server (MariaDB 12.1.2 or higher recommended)
- MySQL management tool or command line (e.g. HeidiSQL)
- .NET SDK 10

# Optional Dependencies (not required for development, required for live)
- Discord App ID
- S3 compatible storage
- STUN + TURN servers

# How To Build
- Sync the repository
- Open GenServices.sln
- Build the solution for x64, Windows (or your architecture & OS if different)
- Edit appsettings.json and fill out any TODO sections (e.g. token settings, database settings)
- Import the SQL structure to your database (GenOnlineService\Database_Structure\structure.sql)
- Run GenOnlineService.exe
