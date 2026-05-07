# Badminton Tournament (.NET)

ASP.NET Core (.NET 10, minimal API) backend with a React 19 + TypeScript + Vite + Tailwind CSS frontend. JSON-file persistence; SignalR for realtime updates; single-process, single deployable.

This is a clean-room rewrite of the existing Node.js app — no code is shared.

## Layout

```
BadmintonTournament.sln
BadmintonTournament.Server/             ASP.NET Core Web API (minimal API)
  Program.cs                            Endpoints + dev proxy + prod static hosting
  ClientApp/                            Vite React+TS+Tailwind project
  wwwroot/                              SPA build output (generated; gitignored)
  config.template.json                  Production config template
```

## Prerequisites

- .NET 10 SDK
- Node.js 20+ and npm

## Development

Run the backend and frontend in two terminals.

```powershell
# Terminal 1 — backend (auto-restart on .cs changes)
dotnet watch run --project BadmintonTournament.Server

# Terminal 2 — frontend (HMR)
cd BadmintonTournament.Server/ClientApp
npm run dev
```

Open `http://localhost:5120` (the ASP.NET Core URL). In development the server:

- Serves `/api/*` directly from .NET (e.g. `/api/health`).
- Forwards every other request to the Vite dev server on `http://localhost:5173` via YARP, including the WebSocket upgrade used by Vite HMR.

You can also open Vite directly at `http://localhost:5173`, but `/api/*` won't resolve there unless you configure a Vite-side proxy. The `:5120` URL is the recommended dev entry point.

### Health check

```
GET /api/health  ->  { "status": "ok" }
```

The placeholder `App.tsx` fetches this on mount and displays the result.

## Production publish

Produces a self-contained Windows x64 build (the .exe ships with the .NET runtime, the built SPA, and the config template):

```powershell
dotnet publish BadmintonTournament.Server/BadmintonTournament.Server.csproj `
  --self-contained -r win-x64 -c Release `
  -o publish
```

Output folder: `./publish/`. Run with:

```powershell
./publish/BadmintonTournament.Server.exe
```

Then open `http://localhost:5120`. ASP.NET serves the React SPA from `wwwroot/` and the API from `/api/*` on the same port.

The `BuildSpa` MSBuild target runs `npm install` and `npm run build` automatically during publish, so a fresh clone needs no extra steps beyond the `dotnet publish` command.

## SQLite Export

Every successful master-state write also regenerates a sibling SQLite file at `<outputDirectory>/badminton-export.db`. The JSON master is the source of truth; the SQLite file is a derived, read-only analytical view — wiped and rebuilt from scratch on each write inside a single transaction, then atomically swapped over the live file via a `<file>.tmp.<pid>.<ms>` rename. A failed export is logged but never fails the JSON write.

It's intended for:

- Wasp3D scenes that prefer SQL/ODBC binding over JSON polling.
- Ad-hoc analytical queries (`sqlite3 badminton-export.db`).
- Any external SQL tool that wants tournament results / standings / match history without parsing the master JSON.

### Configuration

`appsettings.json` → `Persistence`:

```json
{
  "EnableSqliteExport": true,
  "SqliteExportFilename": "badminton-export.db"
}
```

Set `EnableSqliteExport: false` to skip the export entirely (no DB file is created).

### Schema

Denormalized for query, not for storage — match rows duplicate team labels and country codes so a scoreboard view binds in a single SELECT. SQLite 3 standard, no extensions.

```
Players(id PK, name, countryCode, countryName, photo, createdAt)
  index countryCode

Tournaments(id PK, name, type, format, status, teamCount,
            championTeamId, championLabel,
            createdAt, updatedAt, completedAt)

Matches(id PK, tournamentId, tournamentName, stage, stageLabel,
        groupId, round, slot,
        teamAId, teamALabel, teamACountry,
        teamBId, teamBLabel, teamBCountry,
        gamesWonA, gamesWonB,
        complete, winnerTeamId, winnerLabel,
        servingPlayerId, servingTeamId,
        createdAt, updatedAt, completedAt)
  indexes tournamentId, complete, stage, winnerTeamId

Games(matchId, gameIndex, scoreA, scoreB, winner)
  PK (matchId, gameIndex), index matchId

Teams(id, tournamentId, label, seed, country)
  PK (id, tournamentId)

TeamPlayers(teamId, playerId, playerName)
  index teamId
```

`completedAt` is heuristic — the master state has no explicit completion timestamp, so we use `updatedAt` when `complete = 1` (matches) or `status = 'complete'` (tournaments), else `NULL`.

`teamACountry` / `teamBCountry` / `Teams.country` are populated only when every player on the team shares the same country code (mirrors the team-flag logic the wasp views use); mixed-country teams emit `NULL`.

### Treat as read-only

The exporter overwrites the file on every write. Any external write to `badminton-export.db` is wiped on the next master-write. If you need to keep an extracted snapshot, copy the file out — don't write into it.

## What's intentionally not here yet

- SignalR (added in a later commit).
- The data layer / JSON persistence (added in a later commit).
- Any application logic ported from the Node version.

This commit is scaffolding only.
