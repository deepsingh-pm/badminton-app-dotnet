# Badminton Tournament Scoring v1.0.0 — Project Summary

## What we built

A Windows desktop application for scoring badminton tournaments and quick matches, with live data integration for Wasp3D broadcast graphics. Single-binary deployment, no installation required, runs on any Windows PC and serves a browser-based scoring interface on the local machine.

## Stack

**Backend**
- .NET 10 + ASP.NET Core (minimal API)
- EF Core + SQLite as primary persistence
- SignalR for real-time multi-tab sync
- Swashbuckle / OpenAPI for API documentation
- Self-contained single-file publish (no .NET runtime needed on target machine)

**Frontend**
- React 19 + TypeScript + Vite
- Tailwind CSS v4 (CSS-first config)
- @microsoft/signalr client
- lucide-react icons

**Persistence model**
- SQLite database is the source of truth (`badminton.db`)
- Human-readable JSON export written alongside on every save (`badminton-export.json`)
- Player photos and country flags stored on a configurable shared drive — same files consumed by both the web UI and Wasp3D scenes

## Features

**Scoring**
- Quick Match (singles or doubles) for ad-hoc games
- Full tournaments with snake-seeded groups (4/6/8/12/16 teams) auto-progressing to knockout brackets
- Configurable rules: points-to-win, win-by-2 cap, best of N games
- Service tracking with BWF-compliant rotation (winner-serves singles; doubles parity rule)
- Manual server override (tap any player to set them as current server)
- Undo with full history (reverses score AND service correctly)
- Operator picks starting server before each game; required state before scoring begins

**Wasp3D broadcast integration**
- Five scene-shaped HTTP endpoints serving denormalized JSON for direct binding:
  - Live scoreboard (`/api/wasp/current-match`)
  - Upcoming matches
  - Bracket visualization
  - Group standings
  - Player photo cards
- Configurable shared-drive paths for flag and player photo assets
- Wasp3D scenes can either poll the endpoints (recommended for first integration) or subscribe via SignalR for push updates

**Real-time sync**
- SignalR hub broadcasts events on every write (`tournament`, `live`, `meta`, `player`, `deleted`)
- Multi-tab/multi-operator scoring stays in sync without page refresh
- Inline connection-status indicator on every screen — bold red OFFLINE warning when disconnected
- Scoring controls auto-disable when server is unreachable to prevent silent no-ops

**Operator UX**
- Country-flag-and-photo player cards
- Alphabetically sorted country dropdown (43 countries)
- Roster auto-fill (typing a player's name suggests previously-entered records)
- 100vh viewport-fit scoring screen (no scrolling on standard displays)
- Photo upload via web UI; files written to the shared drive automatically

**Data integrity**
- Atomic writes (tmp-file + rename pattern)
- Per-instance serialization lock (no concurrent-write corruption)
- Self-healing: if SQLite write fails, JSON export retries on next save
- Migration utility: existing v1 JSON-primary deployments auto-upgrade to v2 SQL on first startup
- Path-traversal hardened asset endpoints (rejects `..`, drive prefixes, null bytes)

## Distribution

- Single 50 MB ZIP file
- Extract anywhere, double-click `start.bat`
- Browser opens to the scoring app
- Self-contained .NET runtime bundled — no installer, no .NET install required
- Works regardless of where the user extracts (path-independent via WebApplicationOptions)
- start.bat automatically kills any orphaned previous-instance process on the configured port
- Configuration via plain-text `config.json` (port, output directory, asset paths, Swagger toggle)

## Documentation

- `USER-MANUAL.md` — operator reference (scoring workflows, corrections, network setup)
- `WASP3D-INTEGRATION.md` — graphics team integration guide (endpoint reference, field bindings, worked scene examples)
- `README.md` — developer onboarding (architecture, stack, folder structure, build pipeline)
- `README.txt` (in distribution) — end-user quick start
- Live API documentation at `/swagger`

## Testing

- 90 backend tests (xUnit, integration via WebApplicationFactory)
- 41 frontend tests (vitest)
- Curl-parity discipline: every Wasp3D endpoint byte-verified against reference implementation
- Schema-lock tests prevent accidental field regrowth on view payloads
- Regression tests for every non-trivial bug fix landed during development

## Architectural decisions worth highlighting

- **JSON-primary → SQL-primary midway through development.** Original architecture stored JSON on disk with a SQLite export. Switched to SQL-as-source-of-truth with JSON export to align with the team's existing soccer/cricket app stack.
- **Shared-drive single source of truth for assets.** Photos and flags live as files on a configurable shared drive, consumed identically by the web UI and Wasp3D scenes. No duplicate storage, no inline base64 bloat.
- **Wasp3D HTTP-pull pattern** instead of UDT-projection (deliberate v1 scope choice; UDT projection deferred for future iteration).
- **No authentication** (LAN-only deployment, scoped to internal use).
- **JSON-on-the-wire even with SQL persistence.** The HTTP API contract is JSON; SQL is purely a persistence implementation detail.