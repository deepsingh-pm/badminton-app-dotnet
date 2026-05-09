# Wasp3D Integration Guide

For the broadcast graphics team wiring Wasp3D scenes against the badminton scoring server.

This is a practical wiring reference, not an architecture document. Read it once, follow the pre-flight, then jump to the endpoint section that matches the scene you're building.

---

## 1. Audience and purpose

**You are:** a graphics tech building a Wasp3D scene (live scoreboard, "next on court" card, bracket visualization, group standings table, player intro) that needs to display data from the badminton tournament currently being scored.

**The contract:** the scoring server emits flat-ish JSON payloads on a small set of HTTP endpoints. Each payload is sized for one specific scene type. Your scene binds field paths (like `teamA.label`, `currentScoreA`, `gamesWonA`) directly to graphic elements. The server keeps the data current; you just refetch.

**You do not need to:** parse the master state, join across endpoints, derive scores from rallies, or compute serving rotation. That's all done server-side. If a field you want isn't in the payload, that's a server-side change request — see [§6 When to ask for changes](#6-when-to-ask-for-changes).

---

## 2. Pre-flight checklist

Run through this once before you start wiring. All five items are quick.

### 2.1 Confirm the server URL

The operator will tell you `host:port` (default `127.0.0.1:3000` if running on the same machine, otherwise the operator's LAN IP and port). Open `http://<host>:<port>/api/health` in a browser. You should see:

```json
{"status":"ok"}
```

If you don't, the server isn't running, isn't bound to the IP you're hitting, or the port is wrong. Talk to the operator before going further.

While you're there, hit `http://<host>:<port>/swagger` — it's an interactive index of every endpoint and is the fastest way to poke at live data while you're wiring.

### 2.2 Network drive setup

The scoring server emits **file paths**, not images. Your rendering machine reads those files itself. The two roots are:

| Asset | Default path |
| --- | --- |
| Flags | `X:\Wasp3D\Textures\Flags\` |
| Player photos | `X:\Wasp3D\Textures\Players\` |

Both must resolve to the **same drive letter on both machines** — the operator's machine (where the server runs and config is set) and your rendering machine (where Wasp3D opens the files). If the operator has `X:` mapped to `\\fileserver\wasp3d` and you don't, every flag and photo will be a missing-texture pink square.

If you can't use `X:`, the operator can change the config — but coordinate with them so the change lands once and on both ends.

### 2.3 Flag library: lipis flag-icons

Recommended source: [github.com/lipis/flag-icons](https://github.com/lipis/flag-icons), MIT-licensed.

Copy the PNGs into `X:\Wasp3D\Textures\Flags\`. The server's default config names files by **country name** (the `filenameKey: "name"` setting), so you want files like:

```
X:\Wasp3D\Textures\Flags\India.png
X:\Wasp3D\Textures\Flags\China.png
X:\Wasp3D\Textures\Flags\South Korea.png
X:\Wasp3D\Textures\Flags\Türkiye.png
```

The lipis library ships files named by ISO-2 code (`in.svg`, `cn.svg`). You'll need to either rename them on copy, or change the server config to `filenameKey: "code"` and `extension: "svg"` and `Wasp3dPath` accordingly. Either works — pick one and stay consistent.

A missing flag file does not break anything — Wasp3D shows its own fallback. The server still emits a `flagPath` regardless.

### 2.4 Player photos

Default config names photo files by **player ID** (the `filenameKey: "id"` setting):

```
X:\Wasp3D\Textures\Players\p_2tl1791m.jpg
X:\Wasp3D\Textures\Players\p_8eu5puyl.jpg
```

Player IDs are stable strings minted when the operator first adds a player. To find the ID for a specific player, hit `/api/state` and look under `players` — the keys are the IDs.

### 2.5 The asset drive is shared with the web UI

Worth flagging up front: the same files at `X:\Wasp3D\Textures\Flags\` and `X:\Wasp3D\Textures\Players\` that your scenes bind to are **also what the operator's web UI displays.** The web UI fetches them through a server-side proxy (`/api/asset/photo/{id}.jpg`, `/api/asset/flag/{name}.png`); your scenes load them directly off the network drive. Same files, two consumers.

Practically: if you drop a new flag PNG on the share, it appears both in the operator's tournament-setup screen *and* in your bracket scene the next time either fetches it. There's no separate "operator copy" / "broadcast copy" anymore — single source of truth. If the operator uploads a new player photo via the web UI's photo picker, the bytes are written to `X:\Wasp3D\Textures\Players\<playerId>.jpg`; your player intro scene picks it up next refresh.

### 2.6 Sanity test

Hit `http://<host>:<port>/api/wasp/current-match` in a browser. If a match is being scored, you'll see a populated payload. If not, you'll see `{"exists": false, ...}` — that's normal between matches. Either is fine for confirming the wiring is alive.

---

## 3. API endpoints

Five Wasp endpoints, one scene type each. All return `application/json` and are read-only — `GET` only.

### 3.1 `GET /api/wasp/current-match`

**Use for:** live scoreboard scenes — the always-on graphic that updates as the operator scores.

**Sample response:**

```json
{
  "exists": true,
  "matchId": "m_11rhqn14",
  "tournamentId": "trn_2s8r9nv3",
  "tournamentName": "Asia Cup Round 1",
  "stage": "knockout",
  "stageLabel": "Semi-final 1",
  "status": "live",
  "teamA": {
    "label": "Lakshya Sen",
    "seed": 1,
    "country": "IN",
    "flagPath": "X:\\Wasp3D\\Textures\\Flags\\India.png",
    "players": [
      {
        "id": "p_2tl1791m",
        "name": "Lakshya Sen",
        "flagPath": "X:\\Wasp3D\\Textures\\Flags\\India.png",
        "photoPath": "X:\\Wasp3D\\Textures\\Players\\p_2tl1791m.jpg"
      }
    ]
  },
  "teamB": {
    "label": "Viktor Axelsen",
    "seed": 2,
    "country": "DK",
    "flagPath": "X:\\Wasp3D\\Textures\\Flags\\Denmark.png",
    "players": [
      {
        "id": "p_8eu5puyl",
        "name": "Viktor Axelsen",
        "flagPath": "X:\\Wasp3D\\Textures\\Flags\\Denmark.png",
        "photoPath": "X:\\Wasp3D\\Textures\\Players\\p_8eu5puyl.jpg"
      }
    ]
  },
  "game1": { "scoreA": 21, "scoreB": 18, "winner": "teamA" },
  "game2": { "scoreA": 17, "scoreB": 21, "winner": "teamB" },
  "game3": { "scoreA": 12, "scoreB": 9,  "winner": null },
  "currentGameIndex": 2,
  "currentGameNumber": 3,
  "currentScoreA": 12,
  "currentScoreB": 9,
  "gamesWonA": 1,
  "gamesWonB": 1,
  "complete": false,
  "winnerLabel": "",
  "winnerSide": null,
  "servingPlayerId": "p_2tl1791m",
  "servingTeamId": "A",
  "servingPlayerName": "Lakshya Sen",
  "updatedAt": "2026-05-09T13:42:06.143Z"
}
```

**Status values:** `live` | `scheduled` | `complete` | `none`. When `exists: false`, all other fields are zero/empty defaults — bind defensively or hide the scene.

**Fields a typical scoreboard scene binds:**

| Element | Field |
| --- | --- |
| Side A flag | `teamA.flagPath` |
| Side A label | `teamA.label` |
| Side A current score (big) | `currentScoreA` |
| Side A games won (pip 1, 2) | `gamesWonA` |
| Side A doubles partner names | `teamA.players[0].name`, `teamA.players[1].name` |
| Side A player photo | `teamA.players[0].photoPath` |
| Game 1 / 2 / 3 score line | `game1.scoreA / .scoreB`, `game2.*`, `game3.*` |
| Shuttle indicator side | `servingTeamId` ("A" or "B") |
| Serving player name | `servingPlayerName` |
| Stage caption | `stageLabel` (e.g. "Semi-final 1") |
| Tournament title | `tournamentName` |
| Winner overlay (when match ends) | `complete`, `winnerLabel`, `winnerSide` |

`teamA.country` is empty when a doubles team has mixed nationalities; `teamA.flagPath` is empty in the same case. Bind both and let your team-flag element fall back gracefully.

### 3.2 `GET /api/wasp/upcoming?limit=N`

**Use for:** "next on court" / "coming up" cards shown between matches.

**Query string:** `limit` clamped to `[1, 20]`, default `5`.

**Sample response:**

```json
{
  "count": 3,
  "matches": [
    {
      "matchId": "m_9dauuo2p",
      "tournamentId": "trn_e80pphmh",
      "tournamentName": "Asia Cup Round 1",
      "stage": "knockout",
      "stageLabel": "Semi-final 2",
      "teamALabel": "Anders Antonsen",
      "teamACountry": "DK",
      "teamAFlagPath": "X:\\Wasp3D\\Textures\\Flags\\Denmark.png",
      "teamASeed": 3,
      "teamBLabel": "Kunlavut Vitidsarn",
      "teamBCountry": "TH",
      "teamBFlagPath": "X:\\Wasp3D\\Textures\\Flags\\Thailand.png",
      "teamBSeed": 4,
      "teamAPlayers": [
        { "id": "p_x1", "name": "Anders Antonsen", "photoPath": "X:\\Wasp3D\\Textures\\Players\\p_x1.jpg" }
      ],
      "teamBPlayers": [
        { "id": "p_y1", "name": "Kunlavut Vitidsarn", "photoPath": "X:\\Wasp3D\\Textures\\Players\\p_y1.jpg" }
      ]
    }
  ]
}
```

**Fields a typical "coming up" card binds:**

| Element | Field |
| --- | --- |
| Match stage line | `matches[i].stageLabel` |
| Side A flag / label / seed | `matches[i].teamAFlagPath`, `.teamALabel`, `.teamASeed` |
| Side B flag / label / seed | `matches[i].teamBFlagPath`, `.teamBLabel`, `.teamBSeed` |
| Player photo (singles) | `matches[i].teamAPlayers[0].photoPath` |
| Tournament title | `matches[i].tournamentName` |

The list excludes the current match and is ordered by the same logic the engine uses to pick the next match (group → knockout, round/slot order).

### 3.3 `GET /api/wasp/bracket/{tournamentId}`

**Use for:** bracket visualization scenes during knockouts.

**404** when `tournamentId` is unknown. **400** when the id is malformed.

**Sample response:**

```json
{
  "tournamentId": "trn_2s8r9nv3",
  "tournamentName": "Asia Cup",
  "status": "knockout",
  "hasKnockout": true,
  "rounds": [
    {
      "roundCode": "QF",
      "roundLabel": "Quarter-finals",
      "matches": [
        {
          "matchId": "m_qf1",
          "stageLabel": "Quarter-final 1",
          "slot": 0,
          "status": "complete",
          "teamALabel": "Lakshya Sen",
          "teamACountry": "IN",
          "teamAFlagPath": "X:\\Wasp3D\\Textures\\Flags\\India.png",
          "teamASeed": 1,
          "teamBLabel": "Loh Kean Yew",
          "teamBCountry": "SG",
          "teamBFlagPath": "X:\\Wasp3D\\Textures\\Flags\\Singapore.png",
          "teamBSeed": 8,
          "teamAPlayers": [ { "id": "p_a", "name": "Lakshya Sen", "photoPath": "X:\\Wasp3D\\Textures\\Players\\p_a.jpg" } ],
          "teamBPlayers": [ { "id": "p_b", "name": "Loh Kean Yew", "photoPath": "X:\\Wasp3D\\Textures\\Players\\p_b.jpg" } ],
          "score": "21-15, 21-19",
          "game1": { "scoreA": 21, "scoreB": 15 },
          "game2": { "scoreA": 21, "scoreB": 19 },
          "game3": { "scoreA": 0,  "scoreB": 0 },
          "gamesWonA": 2,
          "gamesWonB": 0,
          "complete": true,
          "winnerLabel": "Lakshya Sen",
          "winnerSide": "A"
        }
      ]
    }
  ]
}
```

**Fields a typical bracket scene binds:**

| Element | Field |
| --- | --- |
| Round heading | `rounds[r].roundLabel` |
| Match cell — top side | `rounds[r].matches[m].teamALabel`, `.teamAFlagPath`, `.teamASeed` |
| Match cell — bottom side | `rounds[r].matches[m].teamBLabel`, `.teamBFlagPath`, `.teamBSeed` |
| Match cell — score string | `rounds[r].matches[m].score` (pre-formatted, e.g. "21-15, 21-19") |
| Highlight winner | `rounds[r].matches[m].winnerSide` ("A" / "B" / null) |
| Status pill | `rounds[r].matches[m].status` ("scheduled" / "live" / "complete") |

`status: "complete"` matches have non-zero gamesWonA/B; `status: "live"` matches have at least one rally scored but no decided winner; `status: "scheduled"` matches have all-zero scores.

`hasKnockout: false` means this tournament has no knockout stage configured. The `rounds` array will be empty.

### 3.4 `GET /api/wasp/standings/{groupId}`

**Use for:** group-stage standings tables shown between group matches.

**404** when `groupId` is unknown.

**Sample response:**

```json
{
  "groupId": "g_0_trn_x",
  "groupName": "Group A",
  "tournamentId": "trn_x",
  "tournamentName": "League Phase",
  "rows": [
    {
      "rank": 1,
      "teamLabel": "Lakshya Sen",
      "teamCountry": "IN",
      "teamFlagPath": "X:\\Wasp3D\\Textures\\Flags\\India.png",
      "P": 3, "W": 3, "L": 0,
      "GF": 6, "GA": 1, "GD": 5,
      "PF": 126, "PA": 84, "PD": 42
    },
    {
      "rank": 2,
      "teamLabel": "Loh Kean Yew",
      "teamCountry": "SG",
      "teamFlagPath": "X:\\Wasp3D\\Textures\\Flags\\Singapore.png",
      "P": 3, "W": 2, "L": 1,
      "GF": 4, "GA": 3, "GD": 1,
      "PF": 120, "PA": 110, "PD": 10
    }
  ]
}
```

**Column glossary:**

| Code | Meaning |
| --- | --- |
| `P` | Played |
| `W` | Won |
| `L` | Lost |
| `GF` | Games for |
| `GA` | Games against |
| `GD` | Game difference (`GF - GA`) |
| `PF` | Points for (cumulative across all games) |
| `PA` | Points against |
| `PD` | Point difference (`PF - PA`) |

Rows are pre-sorted by the same tiebreakers the engine uses to seed the knockout. `rank` is the 1-indexed position in the table.

`teamFlagPath` is empty for mixed-country doubles teams; bind defensively.

### 3.5 `GET /api/wasp/players/{playerId}`

**Use for:** player intro scenes, stat cards, between-points lower-thirds.

**404** when `playerId` is unknown.

**Sample response:**

```json
{
  "playerId": "p_2tl1791m",
  "name": "Lakshya Sen",
  "country": "IN",
  "flagPath": "X:\\Wasp3D\\Textures\\Flags\\India.png",
  "photoPath": "X:\\Wasp3D\\Textures\\Players\\p_2tl1791m.jpg",
  "photo": "",
  "stats": {
    "matchesPlayed": 12,
    "matchesWon": 9,
    "matchesLost": 3,
    "winRate": 0.75,
    "gamesWon": 21,
    "gamesLost": 11,
    "pointsScored": 482,
    "pointsConceded": 367
  },
  "recentMatches": [
    {
      "matchId": "m_xyz",
      "tournamentName": "Asia Cup",
      "stageLabel": "Quarter-final 1",
      "opponentLabel": "Loh Kean Yew",
      "opponentCountry": "SG",
      "opponentFlagPath": "X:\\Wasp3D\\Textures\\Flags\\Singapore.png",
      "result": "won",
      "score": "21-15, 21-19",
      "completedAt": 1778100000000
    }
  ]
}
```

**Fields a typical player card binds:**

| Element | Field |
| --- | --- |
| Player photo | `photoPath` |
| Country flag | `flagPath` |
| Player name | `name` |
| Country code (3-letter caption) | `country` |
| Win rate display | `stats.winRate` (0..1, multiply by 100 for percent) |
| Match count summary | `stats.matchesPlayed`, `.matchesWon`, `.matchesLost` |
| Recent match list | `recentMatches[i]` |

`photo` is a separate inline base64 channel the operator may have uploaded via the web UI — orthogonal to `photoPath`. Most scenes should bind `photoPath`. Use `photo` only if you specifically need an inline data URL.

---

## 4. Update mechanism

You have two patterns. Pick polling for the first integration; consider SignalR only if you have a specific need.

### 4.1 Polling (recommended)

Refetch the endpoint every 1-2 seconds. Trivial network load on a LAN — these payloads are KB-scale, the server is in-process, and SQLite reads come from an in-memory cache.

```
every 1500 ms:
    GET http://<host>:<port>/api/wasp/current-match
    update scene bindings from response body
```

Pros: zero state in your scene, recovers automatically from network blips, works with any HTTP-capable scene engine.

Cons: up to 2 seconds of latency between operator action and overlay update — fine for badminton, where rallies last several seconds.

### 4.2 SignalR client (advanced)

The server runs a SignalR hub at `/hubs/events`. Connect once, listen for events, refetch the relevant Wasp endpoint when an event you care about fires. This drops the latency to roughly server-emit + network.

Hub URL: `http://<host>:<port>/hubs/events`

Events emitted:

| Event | Payload | Fires when | Refetch |
| --- | --- | --- | --- |
| `live` | `{ currentMatchId, nextMatchId }` | Current-match pointer changed | `/api/wasp/current-match`, `/api/wasp/upcoming` |
| `tournament` | `{ id, updatedAt }` | A tournament was created/updated (includes mid-match scoring) | The Wasp endpoint(s) for the affected tournament |
| `deleted` | `{ id }` | A tournament was deleted | All Wasp endpoints |
| `player` | `{ id }` or `{ id, deleted: true }` | A roster player was upserted or deleted | `/api/wasp/players/{id}` |
| `meta` | `{ defaults: { ...rules } }` | Default scoring rules changed | Usually nothing visual |

You'll need a SignalR client library for whatever runtime your scene engine uses (`@microsoft/signalr` for browser/Node, the .NET SignalR client for embedded scripting). The protocol is JSON-based and uses the camelCase property names shown above on the wire.

Polling is simpler and sufficient for almost every overlay we run. Reach for SignalR only when polling latency is provably a problem.

---

## 5. Worked examples

### 5.1 Live scoreboard (singles knockout)

Scene elements and the field each one binds to:

```
[ FlagL ]   teamA.flagPath
[ FlagR ]   teamB.flagPath

NameLeft     teamA.players[0].name        -- "Lakshya Sen"
NameRight    teamB.players[0].name        -- "Viktor Axelsen"

ScoreLeftBig    currentScoreA              -- 12
ScoreRightBig   currentScoreB              -- 9

GamePip A1   gamesWonA >= 1 ? "win" : ""   -- expression in the scene
GamePip A2   gamesWonA >= 2 ? "win" : ""

ShuttleSide  servingTeamId                  -- "A" -> shuttle on left
StagePill    stageLabel                     -- "Semi-final 1"
TitleBar     tournamentName                 -- "Asia Cup"

WinOverlay.visible   complete
WinOverlay.text      winnerLabel             -- "Lakshya Sen"
```

Refetch loop: `GET /api/wasp/current-match` every 1.5s. When `exists` flips false, hide the scene.

### 5.2 Bracket (best-of-3 quarterfinal cell)

For each match cell in `rounds[r].matches[m]`:

```
TopFlag      .teamAFlagPath
TopName      .teamALabel
TopSeed      .teamASeed                     -- "(1)"
TopWinMark   .winnerSide == "A"

BotFlag      .teamBFlagPath
BotName      .teamBLabel
BotSeed      .teamBSeed
BotWinMark   .winnerSide == "B"

ScoreLine    .score                          -- "21-15, 21-19"
StatusPill   .status                         -- live | complete | scheduled
```

Refetch: `GET /api/wasp/bracket/{tournamentId}` every 5s while the bracket scene is visible. Tournament structure changes infrequently; you don't need 1.5s here.

### 5.3 Player photo card (intro shot before quarterfinal)

```
PhotoBig     photoPath
FlagLarge    flagPath
NameBig      name                            -- "Lakshya Sen"
CountryCap   country                         -- "IN"
WinRate      stats.winRate * 100             -- 75
RecentLine   recentMatches[0].stageLabel + ": " + recentMatches[0].result
```

Single fetch on cue from the operator (no refetch loop — the card is shown for a few seconds and then off).

---

## 6. When to ask for changes

The scoring server emits the data; scenes bind to fields. **Don't paper over a missing or awkward field with an in-scene workaround.** Workarounds rot — the next person who picks up the scene won't know why a string is being parsed in three places, and the field they wanted ends up shipped two months later anyway.

Reach out when:

- A field you need isn't in the payload — e.g. you want both ranking points and BWF tier, but only points is exposed.
- The shape is awkward for binding — e.g. a numeric value is sent as a string with units, or you have to walk a nested array to get something a scene treats as scalar.
- A computation you'd do in-scene is identical across multiple scenes — e.g. "format games as `21-15, 21-19`". (`bracket` already exposes this as `score`; if you need it elsewhere, ask.)
- The same JSON path means different things depending on context.

What to send: scene name, field path you tried to bind, what you wanted to display, what's wrong with the current shape. The scoring-app team owns the API and turns server-side changes around quickly. Don't be shy.

---

## 7. Common questions

### What happens when the server is offline mid-broadcast?

Your scene's last successful fetch stays rendered. Subsequent polls fail (HTTP timeout / connection refused) — scenes should treat that as "keep the last frame; do not zero out." When the server comes back, the next poll succeeds and the scene continues. There is no replay or backfill — just live state at fetch time.

### How do I handle missing flag / photo files?

Wasp3D shows its own fallback texture (the magenta-pink placeholder, by default). The server emits `flagPath` and `photoPath` regardless of whether the file actually exists on disk — it doesn't open the file itself.

If a specific country or player is missing graphics frequently, that's a graphics-team task: add the file to the network drive at the path the API returned.

### How do I find tournament / group / player IDs?

Two ways:

1. Hit `GET /api/state` — returns the entire master state. Look under `tournaments`, `groups`, `players`. The keys are the IDs.
2. Ask the operator. The IDs are surfaced in the operator UI URL bar when they're on a tournament or match screen.

For one-off scene wiring, the operator-asked path is easier. For automated scenes that pick "the current tournament," fetch `/api/wasp/current-match` first and read `tournamentId` off it, then call `/api/wasp/bracket/{tournamentId}`.

### Do I need to authenticate?

No. The scoring server binds to `127.0.0.1` by default (single machine, no network exposure), or to the operator's LAN IP for multi-machine setups. There's no auth layer and no plan to add one — this is an internal tool on a controlled LAN.

### What's the JSON content type / character encoding?

`application/json; charset=utf-8`. Property names are camelCase. Strings can contain non-ASCII (e.g. "Türkiye") — use UTF-8 throughout.

### Why are paths Windows-style with backslashes?

Wasp3D runs on Windows and binds Windows file paths. The server emits `X:\Wasp3D\Textures\Flags\India.png` directly. In JSON, each backslash is escaped as `\\`, so the wire form is `"X:\\Wasp3D\\Textures\\Flags\\India.png"`. Most JSON parsers de-escape on the way in — the string in your scene is the single-backslash form.

---

## 8. Reference summary

| Item | Value |
| --- | --- |
| Base URL | `http://<host>:<port>` (host/port set in operator's `config.json`) |
| Default port | `3000` |
| All `/api/wasp/*` endpoints | `GET` only, read-only, no auth |
| Content type | `application/json; charset=utf-8` |
| Property naming | camelCase |
| Path format | Windows, double-backslash-escaped in JSON |
| Health check | `GET /api/health` → `{"status":"ok"}` |
| Interactive API index | `http://<host>:<port>/swagger` |
| Realtime hub | `http://<host>:<port>/hubs/events` (SignalR) |
| Master state dump | `GET /api/state` (use to discover IDs) |
| Default flag root | `X:\Wasp3D\Textures\Flags\` |
| Default photo root | `X:\Wasp3D\Textures\Players\` |
| Flag filename key | `name` (e.g. `India.png`) |
| Photo filename key | `id` (e.g. `p_2tl1791m.jpg`) |

Endpoint summary:

| Endpoint | Scene type | 404? |
| --- | --- | --- |
| `GET /api/wasp/current-match` | Live scoreboard | No (returns `exists: false`) |
| `GET /api/wasp/upcoming?limit=N` | "Next on court" cards | No |
| `GET /api/wasp/bracket/{tournamentId}` | Bracket | Yes (unknown id) |
| `GET /api/wasp/standings/{groupId}` | Group standings | Yes (unknown id) |
| `GET /api/wasp/players/{playerId}` | Player card | Yes (unknown id) |

Questions, gaps, or change requests: reach out to the scoring-app team. The contract is intentionally narrow — one scene type per endpoint — so a small change on the server side is usually quicker than a clever scene-side workaround.
