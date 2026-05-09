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

## API Reference

The full HTTP surface — state, tournaments, players, matches, live, meta defaults, and the Wasp3D scene views — is documented via Swashbuckle / OpenAPI and served from the running app:

```
http://localhost:5120/swagger              # browseable Swagger UI
http://localhost:5120/swagger/v1/swagger.json   # raw OpenAPI 3.0 document
```

The same routes are wired up in production (default port 3000): `http://localhost:3000/swagger`. Endpoints are grouped into tags — `State`, `Tournaments`, `Players`, `Matches`, `Meta`, `Wasp3D Views`, `Health` — and the `Wasp3D Views` descriptions explain what overlay scenes typically bind to each one.

The Swagger document's `info.version` is sourced from the [VERSION](VERSION) file at the repo root; the file is copied next to the binary on publish.

### Disabling

Swagger UI is enabled by default — convenient for the graphics team and operators on the internal tool, harmless on the public surface (the app binds to 127.0.0.1 by default). To turn it off:

```jsonc
// appsettings.json (dev) or config.json (prod, next to the .exe)
{
  "Swagger": { "Enabled": false }
}
```

Flipping that flag removes both `/swagger` and `/swagger/v1/swagger.json` from the route table — no service registration either.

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

## Building for Distribution

`Build/build-release.ps1` produces the client-shippable zip. One command, end-to-end:

```powershell
./Build/build-release.ps1
```

What it does:

1. Wipes `dist/`.
2. Builds the production SPA (`npm run build` in `BadmintonTournament.Server/ClientApp/`).
3. Publishes the server self-contained for `win-x64` with `PublishSingleFile=true`, `PublishReadyToRun=true`, `DebugType=None` (no `.pdb`).
4. Reorganizes the publish output into `dist/Badminton App/`, an allowlisted folder containing **exactly** these six entries — anything else fails the build:

   ```
   badminton-tournament.exe   single-file .exe (renamed from BadmintonTournament.Server.exe)
   wwwroot/                   built React SPA
   config.json                user-editable config (port/host + Persistence block)
   start.bat                  launcher: opens browser + runs .exe in console
   README.txt                 user-facing docs only — no dev/.NET/npm content
   LICENSE.txt                placeholder licence
   ```

5. Sweeps recursively for forbidden extensions (`.cs`, `.csproj`, `.tsx`, `.ts`, `.jsx`, `.pdb`, `.user`, `.editorconfig`) and aborts if any leak through.
6. Compresses to `dist/Badminton-App-<version>.zip`. Reports the staged folder size and the zip size.

The `start.bat`, `README.txt`, `LICENSE.txt`, and `config.json` templates live inline at the top of `build-release.ps1` — the script is the single source of truth for everything that ships. Edit there, re-run, ship the new zip.

### Versioning

The zip name embeds the contents of the `VERSION` file at the repo root (currently `v1.0.0`). The version also appears in the README.txt header. To cut a new release:

1. Edit `VERSION` (e.g. `v1.1.0`).
2. Re-run `Build/build-release.ps1`.
3. The zip emerges as `dist/Badminton-App-v1.1.0.zip`.

`dist/` is gitignored — the zip is built on demand, never committed.

### What the client never sees

Nothing under `BadmintonTournament.Server/` (the `.cs`, `.csproj`, `Properties/`, `appsettings.json`, etc.) lands in the staged folder. The single-file publish bundles every assembly + the .NET runtime into the .exe, so the SPA in `wwwroot/` is the only directory that ships next to it. The pre-zip allowlist + blocklist are belt-and-braces against accidental future leaks.

### Skipping the zip

`./Build/build-release.ps1 -SkipZip` stops after producing `dist/Badminton App/` — useful for spot-checks during pipeline edits.

## Wasp3D Flag Paths

Every `/api/wasp/*` endpoint that surfaces a country flag emits a `flagPath` field. The value is a Windows-style file path constructed entirely from `Persistence.Assets.Flags` config — the server never reads or serves the flag image itself; the Wasp3D rendering machine does, off the path it's handed. (Web overlays that want a CDN URL can compose `https://flagcdn.com/w80/<code>.png` from the country code.)

### Resolution rule

```
flagPath = "<wasp3dPath>\<filenameValue>.<extension>"

filenameValue =
  country.name   when FilenameKey = "name"   (default)
  country.code   when FilenameKey = "code"

empty string   when country is null OR the chosen filenameValue is empty
```

The single backslash between `<wasp3dPath>` and `<filenameValue>` is intentional — it's the literal Windows path separator. (When emitted through JSON it appears as `\\` on the wire because JSON requires backslash escaping; once parsed, it's a single `\`.)

### Configuration keys

`appsettings.json` → `Persistence.Assets.Flags`:

```json
{
  "Wasp3dPath": "X:\\Wasp3D\\Textures\\Flags",
  "FilenameKey": "name",
  "Extension":   "png"
}
```

| Key | Type | Default | Meaning |
|---|---|---|---|
| `Wasp3dPath` | string | `X:\Wasp3D\Textures\Flags` | Directory the rendering machine will read flag images from. Backslash-escape inside JSON. No trailing separator. |
| `FilenameKey` | `"name"` \| `"code"` | `"name"` | Which property of the country object becomes the filename stem. `"name"` produces `India.png`; `"code"` produces `IN.png`. |
| `Extension` | string | `"png"` | Filename extension, no leading dot. |

### Worked example

Given the default config above and a player whose country is:

```json
{ "code": "IN", "name": "India" }
```

The resulting `flagPath` (as it appears in `/api/wasp/*` payloads, JSON-escaped on the wire):

```
"X:\\Wasp3D\\Textures\\Flags\\India.png"
```

Switch `FilenameKey` to `"code"` and the same player resolves to:

```
"X:\\Wasp3D\\Textures\\Flags\\IN.png"
```

Switch `Extension` to `"tga"` and: `"X:\\Wasp3D\\Textures\\Flags\\India.tga"`.

### Where flagPath appears

| Endpoint | flagPath locations |
|---|---|
| `GET /api/wasp/current-match` | `teamA.flagPath`, `teamB.flagPath`, every `teamA.players[].flagPath`, every `teamB.players[].flagPath` |
| `GET /api/wasp/upcoming` | every `matches[].teamAFlagPath`, every `matches[].teamBFlagPath` |
| `GET /api/wasp/bracket/{tid}` | every round's every `matches[].teamAFlagPath`, every `matches[].teamBFlagPath` |
| `GET /api/wasp/standings/{gid}` | every `rows[].teamFlagPath` |
| `GET /api/wasp/players/{pid}` | top-level `flagPath` and every `recentMatches[].opponentFlagPath` |

### Edge cases

- **Mixed-country doubles team** (e.g. an Indian + Japanese pair): the team-level `flagPath` and `country` are both empty strings — there's no single flag for a mixed pair. Per-player `flagPath` values are still populated individually, so a scene that wants to show two side-by-side flags binds `players[0].flagPath` and `players[1].flagPath`.
- **Player with `country: null`**: `flagPath` is `""` everywhere it would normally appear for that player. `country` (the code) is also `""`.
- **Country code present but missing from the COUNTRY_NAMES table**: the configured key still applies; if `FilenameKey="name"` and the lookup fails, `name` falls back to the code. Add new entries to `Persistence/Countries.cs` (and the matching frontend `lib/countries.ts`) to keep both sides in sync.

### Operational notes

- The server never opens the flag file — it just templates the path string. A misspelled `Wasp3dPath` won't fail the API; the Wasp3D scene will just render a missing-asset placeholder.
- Changing `Wasp3dPath` requires a server restart (config is read at startup).
- The same path string is also visible in the SQLite export's `Matches.teamA/BCountry` columns? — No: SQLite carries `country` codes only. `flagPath` is a Wasp-view-only construct; SQL consumers compose their own paths if they need them.

## Wasp3D Player Photos

Parallel to flag paths: every `/api/wasp/*` endpoint that exposes per-player data emits a `photoPath` field templated from `Persistence.Assets.Photos` config. The server never reads or serves the photo file — the rendering machine does, off the path it's handed. Photos are stored as files on a network drive, identified by player ID (or name, depending on `FilenameKey`).

The existing `Player.photo` field on master state — the operator-uploaded inline base64 data URL — is unchanged and orthogonal. `photoPath` is the new file-path channel; `photo` is the legacy inline channel. Both ship side by side on `/api/wasp/players/{pid}`.

### Resolution rule

```
photoPath = "<wasp3dPath>\<filenameValue>.<extension>"

filenameValue =
  player.id     when FilenameKey = "id"   (default)
  player.name   when FilenameKey = "name"

empty string   when the chosen filenameValue is null or empty
```

Same single-backslash convention as flags: it's the literal Windows separator and shows up as `\\` only when JSON-escaped on the wire.

### Configuration keys

`appsettings.json` → `Persistence.Assets.Photos`:

```json
{
  "Wasp3dPath": "X:\\Wasp3D\\Textures\\Players",
  "FilenameKey": "id",
  "Extension":   "jpg"
}
```

| Key | Type | Default | Meaning |
|---|---|---|---|
| `Wasp3dPath` | string | `X:\Wasp3D\Textures\Players` | Directory the rendering machine will read photo images from. Backslash-escape inside JSON. No trailing separator. |
| `FilenameKey` | `"id"` \| `"name"` | `"id"` | Which property of the player object becomes the filename stem. `"id"` (default, recommended for production) produces `p_hg9yohfa.jpg` — globally unique. `"name"` produces `Alice.jpg` — fine for casual setups, but breaks if two players share a name. |
| `Extension` | string | `"jpg"` | Filename extension, no leading dot. |

### Worked example

Given the default config above and a player:

```json
{ "id": "p_hg9yohfa", "name": "Alice", "country": { "code": "IN", "name": "India" } }
```

The resulting `photoPath` (as it appears in `/api/wasp/*` payloads, JSON-escaped on the wire):

```
"X:\\Wasp3D\\Textures\\Players\\p_hg9yohfa.jpg"
```

Switch `FilenameKey` to `"name"` and the same player resolves to:

```
"X:\\Wasp3D\\Textures\\Players\\Alice.jpg"
```

Switch `Extension` to `"png"` and: `"X:\\Wasp3D\\Textures\\Players\\p_hg9yohfa.png"`.

### Where photoPath appears

| Endpoint | photoPath locations |
|---|---|
| `GET /api/wasp/current-match` | every `teamA.players[].photoPath`, every `teamB.players[].photoPath` |
| `GET /api/wasp/upcoming` | every `matches[].teamAPlayers[].photoPath`, every `matches[].teamBPlayers[].photoPath` |
| `GET /api/wasp/bracket/{tid}` | every round's every `matches[].teamAPlayers[].photoPath`, `teamBPlayers[].photoPath` |
| `GET /api/wasp/standings/{gid}` | none — standings rows are team-level only |
| `GET /api/wasp/players/{pid}` | top-level `photoPath` (alongside top-level `flagPath` and the inline base64 `photo`) |

The `teamAPlayers` / `teamBPlayers` arrays in `upcoming` and `bracket` are new shapes — each entry is `{ id, name, photoPath }`. Per-player `flagPath` is deliberately *not* added to those views; team-level `teamAFlagPath` / `teamBFlagPath` already covers the per-team flag binding.

### Edge cases

- **Player with no uploaded photo file**: `photoPath` is still emitted (the path templates whether or not the file exists). Wasp3D scenes are expected to fall back to a placeholder texture when the file is missing — same pattern as flags.
- **Player with empty name** + `FilenameKey="name"`: `photoPath` is `""` (parallel to the empty-country/empty-flag case). Switching to `FilenameKey="id"` always produces a non-empty path because every player has an id.
- **Inline `Player.photo` base64 still present**: untouched. `/api/wasp/players/{pid}` carries both `photoPath` (file path) and `photo` (inline data URL). Scenes pick whichever channel they bind to.

### Operational notes

- The server never opens the photo file — it just templates the path string. A misspelled `Wasp3dPath` won't fail the API; the Wasp3D scene will render a missing-asset placeholder.
- Changing `Wasp3dPath` requires a server restart (config is read at startup).
- `photoPath` does not appear in the SQLite export. SQL consumers compose their own paths from the player `id` column (which is canonical) if they need to bind to photos.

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
