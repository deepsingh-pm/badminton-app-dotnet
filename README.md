# Badminton Tournament (.NET)

Local-network badminton tournament scoring with broadcast-graphics integration. ASP.NET Core 10 minimal API + EF Core / SQLite persistence + SignalR realtime, with a React 19 + TypeScript + Vite + Tailwind v4 SPA. Single-process, single-deployable Windows binary; the SPA, .NET runtime, database, and config all live in one folder. The operator UI runs in any browser; broadcast graphics consume pre-baked Wasp3D scene payloads from `/api/wasp/*` over the same LAN.

## Architecture

```
                ┌─────────────────────────────────────────┐
                │  Operator browser (React 19 + Vite)     │
                │  Setup screens, scoring screen, brackets│
                └─────────────────────────────────────────┘
                          ▲                  ▲
                  HTTP /api/*       SignalR /hubs/events
                          │                  │
              ┌───────────┴──────────────────┴──────────┐
              │   ASP.NET Core 10 (minimal API)         │
              │   Program.cs                            │
              │  ┌──────────────┐    ┌────────────────┐ │
              │  │ /api/* CRUD  │    │ EventsHub      │ │
              │  │ /api/wasp/*  │    │ (SignalR)      │ │
              │  └──────┬───────┘    └────────────────┘ │
              │         │                               │
              │  ┌──────▼─────────────────────────────┐ │
              │  │  MasterStateRepository             │ │
              │  │  (in-memory cache, gate, mutator)  │ │
              │  └──────┬─────────────────────────────┘ │
              │         │                               │
              │  ┌──────▼──────────┐  ┌──────────────┐  │
              │  │ EF Core +       │  │ JsonExporter │  │
              │  │ SQLite          │──▶ derived JSON │  │
              │  │ (PRIMARY)       │  │ view         │  │
              │  └─────────────────┘  └──────────────┘  │
              └─────────────────────────────────────────┘
                          ▲
                          │  HTTP /api/wasp/*  (poll or SignalR-driven)
                          │
              ┌───────────┴──────────────────────────────┐
              │  Broadcast graphics machine              │
              │  Wasp3D scenes binding flagPath /        │
              │  photoPath / scores / serving indicator  │
              └──────────────────────────────────────────┘
```

**Reading the diagram:**

- The browser is the operator UI. It hits `/api/*` for CRUD and reads from `/hubs/events` (SignalR) for live updates.
- A single `MasterStateRepository` mediates every read and write. Reads return an in-memory snapshot; writes serialize through a `SemaphoreSlim`, persist to SQLite via EF Core, and emit a derived JSON view as a side effect.
- The Wasp3D scene endpoints (`/api/wasp/*`) are read-only views of the same state, sized one-per-scene-type.
- Broadcast graphics live on a separate machine on the same LAN. They consume the Wasp endpoints over HTTP — there's no UDT projection or shared filesystem, just pull-on-demand.

## Quick Start (developer)

```powershell
# 1. Clone
git clone <repo-url>
cd "Badminton App .NET"

# 2. Build & restore — does .NET restore + npm install + Vite build
dotnet build

# 3. Run the dev server in two terminals.

# Terminal A — backend (auto-restart on .cs / .csproj changes)
dotnet watch run --project BadmintonTournament.Server

# Terminal B — frontend (Vite HMR)
cd BadmintonTournament.Server/ClientApp
npm run dev
```

Open `http://localhost:5120` — the .NET dev URL. In Development:

- `/api/*` is served directly from .NET (`/api/health` → `{"status":"ok"}`).
- `/swagger` serves the interactive API index ([Swashbuckle UI](#api-reference)).
- Every other request is forwarded to the Vite dev server on `:5173` via YARP, including the WebSocket upgrade for HMR.

You can also hit `:5173` directly, but `/api/*` won't resolve there. Use `:5120` as the dev entry point.

### Run tests

```powershell
# Server tests (xUnit)
dotnet test tests/BadmintonTournament.Tests/BadmintonTournament.Tests.csproj

# Client tests (vitest)
cd BadmintonTournament.Server/ClientApp
npm test
```

The server suite spins up a `WebApplicationFactory<Program>` per test class, so the integration tests (StateApi, SignalR, WaspViews, FlagPath, PhotoPath, ServiceTracking, Persistence) exercise the full HTTP / SignalR pipeline against a temp SQLite database — no mocks.

## Stack

| Layer | Choice | Why |
|---|---|---|
| Backend | ASP.NET Core 10 minimal API | Smallest viable surface for `/api/*` + `/hubs/*`. No MVC overhead. |
| Persistence | EF Core 10 + SQLite | Single-file DB ships next to the .exe. Zero ops; no separate engine. |
| Realtime | SignalR | First-party with ASP.NET Core, automatic WebSocket fallback. |
| API docs | Swashbuckle | Interactive UI + OpenAPI JSON. Used by the graphics team to inspect the Wasp endpoints. |
| Frontend | React 19 + TypeScript | Standard. Hooks-only — no Redux, no MobX. |
| Bundler | Vite 8 | HMR via the dev proxy; production build emitted into `wwwroot/`. |
| Styles | Tailwind v4 | Design tokens in CSS, not JS — no `tailwind.config.js`. |
| Frontend tests | vitest | Vite-native, near-zero config. |
| Server tests | xUnit + WebApplicationFactory | Black-box integration tests against a real Kestrel host. |

## Folder structure

| Path | Purpose |
|---|---|
| [`BadmintonTournament.Server/`](BadmintonTournament.Server/) | ASP.NET Core project. The deployed binary. |
| [`BadmintonTournament.Server/Program.cs`](BadmintonTournament.Server/Program.cs) | Service registration, middleware pipeline, dev-proxy + prod-static branch, `/api/health`. |
| [`BadmintonTournament.Server/Persistence/`](BadmintonTournament.Server/Persistence/) | Data layer + Wasp view builders. See breakdown below. |
| [`BadmintonTournament.Server/Realtime/`](BadmintonTournament.Server/Realtime/) | `EventsHub` — the SignalR hub that broadcasts `tournament` / `live` / `meta` / `player` / `deleted` events. |
| [`BadmintonTournament.Server/ClientApp/`](BadmintonTournament.Server/ClientApp/) | Vite React + TS + Tailwind project. Built into `wwwroot/` on publish. |
| [`BadmintonTournament.Server/ClientApp/src/screens/`](BadmintonTournament.Server/ClientApp/src/screens/) | Top-level screens: Home, SetupScreen (tournament), DayMatchSetupScreen (Quick Match), TournamentScreen, ScoringScreen, DefaultsPanel. |
| [`BadmintonTournament.Server/ClientApp/src/lib/`](BadmintonTournament.Server/ClientApp/src/lib/) | Pure helpers: scoring rules, country list, packing, player resolver. |
| [`BadmintonTournament.Server/ClientApp/src/components/`](BadmintonTournament.Server/ClientApp/src/components/) | Reusable UI primitives: Flag, Avatar, ShuttleIcon, PlayerInputBlock, MatchRow, RulesPicker. |
| [`BadmintonTournament.Server/wwwroot/`](BadmintonTournament.Server/wwwroot/) | Built SPA output. Generated; gitignored. |
| [`BadmintonTournament.Server/config.template.json`](BadmintonTournament.Server/config.template.json) | Production config skeleton; copied to `config.json` next to the .exe at publish time. |
| [`tests/BadmintonTournament.Tests/`](tests/BadmintonTournament.Tests/) | xUnit integration tests for the server. |
| [`Build/build-release.ps1`](Build/build-release.ps1) | One-shot production-zip builder. |
| [`VERSION`](VERSION) | Release version (e.g. `v1.0.0`). Read by Swashbuckle at startup; embedded in the release zip name. |

### Persistence/ breakdown

| File | Role |
|---|---|
| [`MasterStateRepository.cs`](BadmintonTournament.Server/Persistence/MasterStateRepository.cs) | Single in-process owner of state. In-memory cache, `WithLockAsync` write queue, EF persist + JSON export. |
| [`BadmintonDbContext.cs`](BadmintonTournament.Server/Persistence/BadmintonDbContext.cs) | EF Core context. DbSets, indexes, no FK constraints (preserves v1 orphan-tolerance). |
| [`Entities/Entities.cs`](BadmintonTournament.Server/Persistence/Entities/Entities.cs) | Entity classes: PlayerEntity, TournamentEntity, GroupEntity, GroupTeamEntity, TeamEntity, TeamPlayerEntity, MatchEntity, GameEntity, MetaEntity, LiveEntity. |
| [`Migrations/`](BadmintonTournament.Server/Persistence/Migrations/) | EF Core migrations (auto-generated; apply via `MigrateAsync` on startup). |
| [`PersistenceMapper.cs`](BadmintonTournament.Server/Persistence/PersistenceMapper.cs) | Two-way bridge: `MasterState` ↔ entity graph. Wipe-and-rewrite persist, hydrate-via-MatchPrecompute read. |
| [`JsonExporter.cs`](BadmintonTournament.Server/Persistence/JsonExporter.cs) | Atomic-write of the derived JSON view (best-effort; failure is logged, SQL is authoritative). |
| [`LegacyJsonImporter.cs`](BadmintonTournament.Server/Persistence/LegacyJsonImporter.cs) | One-shot v1→v2 upgrade: detects an existing `badminton.json`, populates SQLite, renames to `.v1.bak`. |
| [`StateBuilder.cs`](BadmintonTournament.Server/Persistence/StateBuilder.cs) | Tournament-skeleton helpers + the v1/v2/v3 JSON migration framework (now invoked only by LegacyJsonImporter). |
| [`MatchPrecompute.cs`](BadmintonTournament.Server/Persistence/MatchPrecompute.cs) | Match expansion (thin → full): teams, currentGame, gamesWon, complete, winner, stage label, service. |
| [`StateApiEndpoints.cs`](BadmintonTournament.Server/Persistence/StateApiEndpoints.cs) | All `/api/*` route mappings + handlers + Swagger annotations. |
| [`WaspViews.cs`](BadmintonTournament.Server/Persistence/WaspViews.cs) | Per-request derivation of the five Wasp3D scene payloads. Field schemas are documented in the file header. |
| [`Models.cs`](BadmintonTournament.Server/Persistence/Models.cs) | Runtime record types (`MasterState`, `Match`, `Team`, `Game`, etc.). The canonical in-memory shape. |
| [`PersistenceOptions.cs`](BadmintonTournament.Server/Persistence/PersistenceOptions.cs) | `appsettings.json` → `Persistence.*` binding (output dir, master filename, JSON export, database, asset roots). |
| [`Countries.cs`](BadmintonTournament.Server/Persistence/Countries.cs) | ISO-2 → name table. Mirror of `lib/countries.ts`. Add new entries to both. |
| [`JsonOptionsFactory.cs`](BadmintonTournament.Server/Persistence/JsonOptionsFactory.cs) | Single canonical `JsonSerializerOptions` (camelCase, LF line endings, relaxed escape, custom Country converter). |
| [`ApiDocumentationDtos.cs`](BadmintonTournament.Server/Persistence/ApiDocumentationDtos.cs) | Documentation-only DTOs surfaced through `.Produces<T>()` / `.Accepts<T>()` for Swagger schemas. Runtime handlers don't bind to these. |

## Persistence

SQLite is the source of truth. Every successful write goes through one transaction in `BadmintonDbContext`, then a derived JSON view is emitted as a best-effort side effect. Reads come from an in-memory `MasterState` cache hydrated once at startup.

### Layout on disk

```
scoring-output/
├── badminton.db                  primary (SQLite, EF Core managed)
├── badminton.db-shm              SQLite working file (transient)
├── badminton.db-wal              SQLite working file (transient)
└── badminton-export.json         derived JSON mirror (rebuilt every save)
```

### Configuration

`appsettings.json` → `Persistence`:

```json
{
  "OutputDirectory": "./scoring-output",
  "MasterFilename": "badminton.json",
  "PrettyPrint": true,
  "EnableJsonExport": true,
  "JsonExportFilename": "badminton-export.json",
  "Database": {
    "DatabaseFilename": "badminton.db"
  }
}
```

| Key | Default | Purpose |
|---|---|---|
| `OutputDirectory` | `./scoring-output` | Where the database + JSON export live. Resolved relative to the .exe in production. |
| `MasterFilename` | `badminton.json` | Legacy v1 filename — used for `/api/config` display and v1→v2 import detection. |
| `PrettyPrint` | `true` | Indented JSON output. |
| `EnableJsonExport` | `true` | Toggles the derived JSON view. SQL stays authoritative either way. |
| `JsonExportFilename` | `badminton-export.json` | Filename of the JSON export. |
| `Database.DatabaseFilename` | `badminton.db` | SQLite file name under `OutputDirectory`. |
| `Database.ConnectionString` | (computed) | Optional explicit override of the SQLite connection string. |

### v1 → v2 migration

Existing v1 deployments (JSON-as-primary) upgrade in place: on first start, `LegacyJsonImporter` detects an existing `<output>/badminton.json` with no SQLite database present, parses the JSON via the v1/v2/v3 migration framework in `StateBuilder.cs`, populates the database, and renames the JSON file to `badminton.json.v1.bak` so it never re-imports.

### Schema

EF Core managed via migrations under `Persistence/Migrations/`. Run `dotnet ef migrations add <Name> --project BadmintonTournament.Server --output-dir Persistence/Migrations` to add new migrations during development.

Tables: `Players`, `Tournaments`, `Groups`, `GroupTeams`, `Teams`, `TeamPlayers`, `Matches`, `Games`, `Meta`, `Live`. See the canonical schema dump in the [v2 persistence rewrite commit](https://github.com/your-org/your-repo/commit/v2-sql-primary) (also pasted into [`PersistenceMapper.cs`](BadmintonTournament.Server/Persistence/PersistenceMapper.cs)'s file header) for the column-by-column SQL. Indexes mirror the v1 SqliteExporter set so analytical queries that worked against the derived-export DB still work against the primary.

`Tournament.RulesJson` and `Tournament.BracketJson` and `Game.ServersJson` and `Game.ScorersJson` are JSON columns — list-shaped fields where breaking out a separate table would multiply count without aiding queries.

## API Reference

The full HTTP surface — state, tournaments, players, matches, live, meta defaults, and the Wasp3D scene views — is documented via Swashbuckle / OpenAPI and served from the running app:

```
http://localhost:5120/swagger              # browseable Swagger UI
http://localhost:5120/swagger/v1/swagger.json   # raw OpenAPI 3.0 document
```

The same routes are wired up in production (default port 3000). Endpoints are grouped into tags — `State`, `Tournaments`, `Players`, `Matches`, `Meta`, `Wasp3D Views`, `Health` — and the `Wasp3D Views` descriptions explain what overlay scenes typically bind to each one.

The Swagger document's `info.version` is sourced from the [`VERSION`](VERSION) file at the repo root; the file is copied next to the binary on publish.

To disable: set `Swagger.Enabled` to `false` in `appsettings.json` (dev) or `config.json` (prod). That removes both `/swagger` and `/swagger/v1/swagger.json` from the route table — no service registration either.

## Asset Storage

Player photos and country flags live as **files on a shared drive** — not inline in the master state, not on a CDN. Every consumer (the operator UI, the Wasp3D scenes, ad-hoc graphics tools) reads from the same files. Single source of truth.

### Why it works this way

Pre-this-design, `Player.Photo` carried a `data:image/jpeg;base64,...` data URL. Every API response (`/api/state`, `/api/match/{id}`) re-emitted hundreds of KB of image bytes per player; a tournament with 16 doubles teams pushed `/api/state` over a megabyte per request. The master JSON file ballooned in lockstep.

Wasp3D scenes already bound `flagPath` / `photoPath` strings and read the files from the network drive. The web UI is now the same shape: `/api/asset/{photo,flag}/{filename}` is a thin proxy that streams the file off disk. The master state's `Player.Photo` field is kept for backwards compatibility with the JSON shape but is **always empty in new data** — the file is the source of truth.

### The proxy endpoints

| Endpoint | Purpose |
|---|---|
| `GET /api/asset/photo/{filename}` | Stream a player photo. Filename convention: `<playerId>.{Extension}` (default `.jpg`). |
| `GET /api/asset/flag/{filename}` | Stream a country flag. Filename convention: `<CountryName>.{Extension}` (default `.png`). |
| `POST /api/asset/photo/{playerId}` | Upload bytes from the operator UI's photo picker. Body is the raw image bytes. 5 MB cap. |

All three live under the `Assets` Swagger tag; full schemas at `/swagger`.

### Resolution chain (read)

1. **Wasp3dPath** — `<Persistence.Assets.Photos.Wasp3dPath>/<filename>` (default `X:\Wasp3D\Textures\Players\`). The mapped network drive shared with the broadcast graphics machine.
2. **Local cache** — `<OutputDirectory>/<Persistence.Assets.Photos.LocalCachePath>` (default `<output>/photos/`). Used when the shared drive isn't mapped on this machine (dev box, demo laptop, single-operator setup) or when the operator hasn't dropped the file on the shared drive yet.
3. **404** if neither location has the file.

Same chain for flags, rooted at `Persistence.Assets.Flags.Wasp3dPath` and `Persistence.Assets.Flags.LocalCachePath`.

### Resolution chain (upload)

`POST /api/asset/photo/{playerId}` writes to **Wasp3dPath first**; on IO failure (drive not mapped, ACLs reject the write) the bytes are written to the **local cache** instead. Either outcome lets the upload succeed from the operator's perspective; both directories will be checked on the next read.

### Migration of legacy inline photos

On every startup `PhotoMigrator` walks every player whose `Photo` field starts with `data:image/`, decodes the base64, writes to the photos directory (Wasp3dPath → local cache fallback), and clears the inline field via a `WithLockAsync` mutation. Logged as `[PhotoMigrator] migrated N inline photo(s) to disk; failed K`. Idempotent — a re-run on already-migrated state is a no-op (the field is empty).

### Frontend pieces

- [`Avatar`](BadmintonTournament.Server/ClientApp/src/components/Avatar.tsx) takes a `src` URL and falls back to a name-initials placeholder via `onError`. Callers in scoring screens compose `/api/asset/photo/${player.id}.jpg`; the form preview in `PlayerInputBlock` uses a transient `data:` URL for the moment between picking and submitting.
- [`Flag`](BadmintonTournament.Server/ClientApp/src/components/Flag.tsx) tries `/api/asset/flag/{Country Name}.png` first and falls back to `flagcdn.com` only if the local proxy 404s — keeps dev environments without the shared drive functional without dropping the visual.
- [`uploadPhotoDataUrl`](BadmintonTournament.Server/ClientApp/src/api.ts) and [`uploadInlinePhotos`](BadmintonTournament.Server/ClientApp/src/lib/playerResolver.ts) form the submit-time upload: setup screens collect data URLs into player records during the form session, and at submit time (between `resolvePlayer` and `saveTournament`) every data URL is uploaded to the shared drive and the inline field is cleared.

### Configuration

`appsettings.json` → `Persistence.Assets.Photos`:

```json
{
  "Wasp3dPath": "X:\\Wasp3D\\Textures\\Players",
  "FilenameKey": "id",
  "Extension": "jpg",
  "LocalCachePath": "photos"
}
```

`Persistence.Assets.Flags` mirrors the same shape with `LocalCachePath: "flags"` and `FilenameKey: "name"`.

The `LocalCachePath` is resolved relative to `OutputDirectory` if it's a relative path; absolute paths and UNC paths pass through unchanged.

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
| `GET /api/wasp/bracket/{tid}` | every round's every `matches[].teamAFlagPath`, `matches[].teamBFlagPath` |
| `GET /api/wasp/standings/{gid}` | every `rows[].teamFlagPath` |
| `GET /api/wasp/players/{pid}` | top-level `flagPath` and every `recentMatches[].opponentFlagPath` |

### Edge cases

- **Mixed-country doubles team** (e.g. an Indian + Japanese pair): the team-level `flagPath` and `country` are both empty strings — there's no single flag for a mixed pair. Per-player `flagPath` values are still populated individually, so a scene that wants to show two side-by-side flags binds `players[0].flagPath` and `players[1].flagPath`.
- **Player with `country: null`**: `flagPath` is `""` everywhere it would normally appear for that player. `country` (the code) is also `""`.
- **Country code present but missing from the COUNTRY_NAMES table**: the configured key still applies; if `FilenameKey="name"` and the lookup fails, `name` falls back to the code. Add new entries to `Persistence/Countries.cs` (and the matching frontend `lib/countries.ts`) to keep both sides in sync.

### Operational notes

- The server never opens the flag file — it just templates the path string. A misspelled `Wasp3dPath` won't fail the API; the Wasp3D scene will just render a missing-asset placeholder.
- Changing `Wasp3dPath` requires a server restart (config is read at startup).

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

### Edge cases

- **Player with no uploaded photo file**: `photoPath` is still emitted (the path templates whether or not the file exists). Wasp3D scenes are expected to fall back to a placeholder texture when the file is missing — same pattern as flags.
- **Player with empty name** + `FilenameKey="name"`: `photoPath` is `""` (parallel to the empty-country/empty-flag case). Switching to `FilenameKey="id"` always produces a non-empty path because every player has an id.
- **Inline `Player.photo` base64 still present**: untouched. `/api/wasp/players/{pid}` carries both `photoPath` (file path) and `photo` (inline data URL). Scenes pick whichever channel they bind to.

### Operational notes

- The server never opens the photo file — it just templates the path string. A misspelled `Wasp3dPath` won't fail the API; the Wasp3D scene will render a missing-asset placeholder.
- Changing `Wasp3dPath` requires a server restart (config is read at startup).

## Production publish

Self-contained Windows x64 build (the .exe ships with the .NET runtime, the built SPA, and the config template):

```powershell
dotnet publish BadmintonTournament.Server/BadmintonTournament.Server.csproj `
  --self-contained -r win-x64 -c Release `
  -o publish
```

Output: `./publish/`. Run with:

```powershell
./publish/BadmintonTournament.Server.exe
```

ASP.NET serves the React SPA from `wwwroot/` and the API from `/api/*` on the same port. The `BuildSpa` MSBuild target runs `npm install` and `npm run build` automatically during publish — a fresh clone needs no extra steps beyond the `dotnet publish` command.

## Building for Distribution

[`Build/build-release.ps1`](Build/build-release.ps1) produces the client-shippable zip. One command, end-to-end:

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
   config.json                user-editable config (port/host + Persistence + Swagger blocks)
   start.bat                  launcher: opens browser + runs .exe in console
   README.txt                 user-facing docs only — no dev/.NET/npm content
   LICENSE.txt                placeholder licence
   ```

5. Sweeps recursively for forbidden extensions (`.cs`, `.csproj`, `.tsx`, `.ts`, `.jsx`, `.pdb`, `.user`, `.editorconfig`) and aborts if any leak through.
6. Compresses to `dist/Badminton-App-<version>.zip`. Reports the staged folder size and the zip size.

The `start.bat`, `README.txt`, `LICENSE.txt`, and `config.json` templates live inline at the top of `build-release.ps1` — the script is the single source of truth for everything that ships. Edit there, re-run, ship the new zip.

The zip is **path-independent**: extract it anywhere, double-click `start.bat`, the app launches and writes `scoring-output/` next to itself. The .exe itself isn't directly launchable from a shortcut — `start.bat` does the working-directory `cd` that lets the .exe find `wwwroot/` and `config.json`.

### Versioning

The zip name embeds the contents of the [`VERSION`](VERSION) file at the repo root (currently `v1.0.0`). The version also appears in the README.txt header and in the Swagger document's `info.version`. To cut a new release:

1. Edit `VERSION` (e.g. `v1.1.0`).
2. Re-run `Build/build-release.ps1`.
3. The zip emerges as `dist/Badminton-App-v1.1.0.zip`.

`dist/` is gitignored — the zip is built on demand, never committed.

### Skipping the zip

`./Build/build-release.ps1 -SkipZip` stops after producing `dist/Badminton App/` — useful for spot-checks during pipeline edits.

## Adding a feature

The established pattern, in order:

1. **Data layer change.** Update [`Models.cs`](BadmintonTournament.Server/Persistence/Models.cs) records first if the feature touches state shape. If the schema changes, update [`Entities/Entities.cs`](BadmintonTournament.Server/Persistence/Entities/Entities.cs) and add an EF migration:
   ```powershell
   dotnet ef migrations add <DescriptiveName> --project BadmintonTournament.Server --output-dir Persistence/Migrations
   ```
   Round-trip new fields through [`PersistenceMapper.cs`](BadmintonTournament.Server/Persistence/PersistenceMapper.cs) and [`MatchPrecompute.cs`](BadmintonTournament.Server/Persistence/MatchPrecompute.cs) where relevant.

2. **API endpoint.** Add the route in [`StateApiEndpoints.cs`](BadmintonTournament.Server/Persistence/StateApiEndpoints.cs) with the full Swagger annotation set: `.WithName / .WithTags / .WithSummary / .WithDescription / .Produces<T> / .Accepts<T>`. New response shapes get a documentation DTO in [`ApiDocumentationDtos.cs`](BadmintonTournament.Server/Persistence/ApiDocumentationDtos.cs).

3. **Frontend.** Add the call to [`api.ts`](BadmintonTournament.Server/ClientApp/src/api.ts), wire the screen, update [`types.ts`](BadmintonTournament.Server/ClientApp/src/types.ts) if response shapes are new.

4. **Test.** Server: an xUnit integration test under [`tests/BadmintonTournament.Tests/`](tests/BadmintonTournament.Tests/) using `WebApplicationFactory<Program>`. Client: a vitest case under `ClientApp/src/lib/__tests__/` for any pure helper.

### Curl-parity testing

For changes that affect the wire shape of `/api/state`, `/api/match/{id}`, or any `/api/wasp/*` endpoint, do a curl-parity check before merging. Spin up the previous version (a tagged commit, or the released zip) on one port and the new version on another, seed both with equivalent state, and `diff` the responses. Identical except for timestamps is the bar — anything else is a contract change that needs a coordinated downstream update.

Same pattern applies to the SignalR event payloads if you change them.

## Document map

| Document | Audience | Path |
|---|---|---|
| README.md | Developers (this file) | [`README.md`](README.md) |
| USER-MANUAL.md | Tournament scorers | [`USER-MANUAL.md`](USER-MANUAL.md) |
| WASP3D-INTEGRATION.md | Broadcast graphics team | [`WASP3D-INTEGRATION.md`](WASP3D-INTEGRATION.md) |
| README.txt | End users (ships in the zip) | Generated by `Build/build-release.ps1` into `dist/Badminton App/README.txt` |
| Swagger UI | API consumers | `http://<host>:<port>/swagger` (live, served by the running app) |

## Known limitations / out of scope

- **No authentication.** The server has no auth layer and binds to `127.0.0.1` by default. For multi-machine LAN setups the operator changes `host` to `0.0.0.0` and opens the port through Windows Firewall — there's no user model. This is a deliberate choice for an internal-tool deployment; don't expose the port to the public internet.
- **LAN-only deployment.** The Wasp3D integration assumes broadcast graphics share a network drive (`X:\Wasp3D\Textures\…`) with the operator machine. Cross-network or cloud deployments would need a different asset distribution story.
- **Single-process.** All scoring goes through one in-process `MasterStateRepository` lock. Multiple operator machines can connect to the same server, but they all serialize through the same gate. Horizontal scaling is not in scope.
- **No UDT projection for Wasp3D.** Graphics scenes pull data via HTTP polling (or SignalR-driven refetch), not via UDT or any other push-based format. See [WASP3D-INTEGRATION.md §4](WASP3D-INTEGRATION.md) for the recommended polling cadence.
- **Windows-only release artifact.** The publish target is `win-x64` only. The .NET source is portable, but the release zip and Wasp3D path conventions assume Windows.
- **No multi-tournament concurrency.** Two operators can score different matches in the same tournament concurrently, but two operators scoring the *same* match will produce a last-write-wins outcome — coordinate offline.
- **Country list is built-in.** Adding a country requires editing both [`Persistence/Countries.cs`](BadmintonTournament.Server/Persistence/Countries.cs) and [`ClientApp/src/lib/countries.ts`](BadmintonTournament.Server/ClientApp/src/lib/countries.ts) and re-publishing.
