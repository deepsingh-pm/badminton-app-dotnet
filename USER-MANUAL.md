# User Manual

Operator's reference for scoring badminton tournaments with the Badminton Tournament app. If you only need to launch the program, see `README.txt` in the install folder. This document covers what to do once the app is open.

---

## 1. Getting Started

### 1.1 The home screen

When you open the app, you land on the home screen. There are two big buttons at the top and, below them, a list titled **Saved** of every tournament and match you've already started.

- **New Tournament** — multi-team event with groups and a knockout bracket. Use this for any event where more than two teams are competing across an evening.
- **Quick Match** — one-off match between two players or two pairs. No groups, no bracket. Use this for casual play, exhibitions, or a single deciding match.

Each row in the **Saved** list shows the tournament name, format (singles or doubles), number of players or pairs, status, and last-updated date. The colored tag on the left is `Match` for Quick Matches and `Tourney` for full tournaments.

To resume a saved event, click its row. To export it as JSON, click the download icon on the right. To delete it, click the trash icon (you'll be asked to confirm).

### 1.2 What happens when you start scoring

The app saves automatically on every action — every point, every server change, every player edit. There is no "Save" button and you cannot lose work by closing the browser tab. The single moving part you need to know about is the data folder; see [§8 Backup and Recovery](#8-backup-and-recovery).

### 1.3 Quick Match vs Tournament

| | Quick Match | Tournament |
| --- | --- | --- |
| Number of teams | 2 | 4, 6, 8, 12, or 16 |
| Group stage | No | Yes (round-robin) |
| Knockout bracket | No | Yes (auto-built when groups complete) |
| Setup time | ~30 seconds | A few minutes |
| Best for | Friendlies, exhibitions, single matches | Club events, leagues, age-group tournaments |

If you're unsure, start with Quick Match. You can always run multiple Quick Matches in an evening and they all save.

---

## 2. Quick Match

### 2.1 Setup

Click **Quick Match** on the home screen. You'll see a setup form with these sections:

1. **Match name.** Free text. Shown on the scoreboard and in the saved-events list. Examples: "Friendly — Lakshya vs Anders", "Court 1 — 7pm".
2. **Format toggle.** Singles or Doubles.
3. **Match rules picker.** Three numbers:
   - **Points to win** — score that wins a game outright (default 21).
   - **Points cap** — score above which a 2-point lead is no longer required (default 30; matches BWF rules).
   - **Best of** — games to win the match (default 2 = best of 3, or 1 = single game, or 3 = best of 5).
   You can change these for any match. Most evening play uses 21/30/2 (BWF singles), but 11/15/2 short-format matches are common in club events.
4. **Player setup.**
   - **Side A** and **Side B** sections. For singles: one player each. For doubles: two players per side.
   - Each player has fields for **name**, **country** (dropdown, sorted alphabetically), and **photo** (optional drag-and-drop image; lives only on the operator's machine, used in player intro graphics if you have them wired).

Once everything is filled in, click **Start Match**. You go straight to the [scoring screen](#4-scoring-a-match).

### 2.2 The roster auto-fills

The first time you add a player, the app remembers their name, country, and photo. The next time you start a match (Quick Match or Tournament), typing the same name suggests the existing player and pre-fills country and photo.

This means your roster grows organically — you never type "Lakshya Sen" twice. The roster lives in the same data folder as the tournaments themselves.

To remove an old player from the roster, edit them out of any tournament that includes them, or delete them via the operator UI's player edit flow. Players that aren't referenced anywhere stay in the roster anyway — they don't take up meaningful space.

---

## 3. Full Tournament

### 3.1 Setup

Click **New Tournament** on the home screen.

1. **Tournament name.** Free text. Shown on every overlay and in the saved-events list.
2. **Format toggle.** Singles or Doubles.
3. **Match rules.** Same three numbers as Quick Match (points to win, points cap, best of). Applies to every match in the tournament.
4. **Team count.** Pick one of: **4, 6, 8, 12, 16**. The app shows you what the format will look like under each option:

   | Teams | Groups | Per group | Advancing | Bracket |
   | --- | --- | --- | --- | --- |
   | 4 | 1 | 4 | Top 4 | SF → F |
   | 6 | 2 | 3 | Top 2 | SF → F |
   | 8 | 2 | 4 | Top 2 | SF → F |
   | 12 | 4 | 3 | Top 2 | QF → SF → F |
   | 16 | 4 | 4 | Top 2 | QF → SF → F |

5. **Player setup.** A list of seeded teams (Team 1 through Team N). For doubles, each team has two players. Type names, pick countries, drop photos as needed. The seed number is also the input order — Team 1 is the top seed.

Click **Create Tournament**. The app:

- Saves the tournament with its rules and roster.
- Snake-seeds the teams into groups.
- Generates the round-robin matches for each group.
- Lands you on the **Tournament screen**.

### 3.2 Snake-seeded group placement

The app seeds groups using a "snake" (boustrophedon) pattern so the highest-seeded teams aren't all stacked into one group.

**Example: 8 teams into 2 groups (Group A and Group B), seeds 1–8 in input order:**

```
Round 1:  Group A gets seed 1.   Group B gets seed 2.
Round 2:  Group B gets seed 3.   Group A gets seed 4.
Round 3:  Group A gets seed 5.   Group B gets seed 6.
Round 4:  Group B gets seed 7.   Group A gets seed 8.
```

Result: Group A holds seeds 1, 4, 5, 8. Group B holds seeds 2, 3, 6, 7. Both groups have a top seed, a #4 seed, etc. — balanced strength.

You don't need to think about this — the app does it for you when you create the tournament. It's just useful to know that the order you type teams matters.

### 3.3 The Tournament screen

Three tabs across the top:

- **Groups** — every group's standings table and the matches that haven't been played yet. Click a match to open the [scoring screen](#4-scoring-a-match).
- **Bracket** — the knockout bracket. Locked (and grayed out) until every group match is complete. Once unlocked, click any match to score it.
- **All Matches** — a flat list of every match in the tournament, sortable by status. Useful when an operator wants to find a specific match across stages.

Standings inside the **Groups** tab sort by these tiebreakers, in order:

1. **Won** — most match wins first.
2. **Game difference** — games won minus games lost.
3. **Point difference** — points scored minus points conceded across all games.

Top N teams from each group (per the table in §3.1) advance to the bracket. The cross-group seeding is canonical: Group A's #1 plays Group B's #2 (and vice versa), and so on. The bracket auto-builds the moment the last group match flips to complete.

---

## 4. Scoring a Match

When you open a match for the first time, the score area is **covered by a server picker overlay**. You cannot score until you tell the app who's serving the first rally.

### 4.1 Step-by-step

1. **Pick the starting server.** The overlay shows every player on both teams. Tap one. The overlay disappears and the score area becomes active. The shuttle icon appears next to the player you picked.

2. **Score points by tapping the score area.**
   - Tap the **left half of the score area** (under team A's score) to add a point to team A.
   - Tap the **right half** (under team B's score) to add a point to team B.
   - The score updates immediately.

3. **The shuttle icon shows the current server.** The app rotates service automatically using BWF rules — see [§5 Service Tracking](#5-service-tracking-rules). You don't have to tell the app who serves next.

4. **Override the server manually if you need to.** Tap a player's name area and you'll be offered a player picker. Pick whoever you actually want serving. Useful when:
   - The auto-rotation got out of sync with what's happening on court (rare, but happens).
   - The match started over and the operator picked the wrong starting server.
   - The operator wants to switch doubles partners mid-game (unusual, but supported).

5. **Undo if you tap the wrong score.** The undo button is at the top of the scoring screen. One press = undo the last point. It also restores the previous server — you don't have to manually fix the shuttle icon.

   Multiple undos work; each press peels off one rally.

6. **Game completion.** When a side reaches **points-to-win** with a 2-point lead, OR reaches **points-cap** outright, the game is over. The app automatically:
   - Marks the game complete.
   - Increments the games-won counter for the winning side.
   - Advances to the next game if the match isn't over.
   - Shows a "pick the starting server" overlay for the next game.

7. **Match completion.** When a side reaches **best-of** games won, the match is over. The app:
   - Marks the match complete.
   - Stamps the winning side as champion of that match.
   - Returns you to whatever you were on before (the Tournament screen, or the home screen for a Quick Match).

### 4.2 The scoreboard at a glance

| Element | What it shows |
| --- | --- |
| Big numbers (left/right) | Current game's score for each side |
| Game pips | Filled circles = games won. Empty circle = current game in progress. |
| Player names | Top of each side. Shuttle icon = current server. |
| Game-history strip | Score line for each completed game (e.g. "21-15, 18-21, 21-19") |
| Stage label | "Quick Match", "Group A — Match 3", "Quarter-final 1", etc. |
| Tournament name | At the top, link back to Tournament screen |

---

## 5. Service Tracking Rules

The app implements BWF service rotation. You don't need to know the rules to score correctly — just tap who scored and the shuttle icon updates itself. But here's what's happening:

### 5.1 Singles

- The winner of each rally serves the next rally.
- Even-numbered scores (0, 2, 4, …) → server stands on their right. Odd-numbered → left. (The app doesn't draw a court diagram; this is just for your awareness.)

### 5.2 Doubles

| Situation | What happens |
| --- | --- |
| Serving side wins the rally | Same player keeps serving. They switch sides on court (your responsibility, not the app's). |
| Serving side loses the rally | Service goes to the **receiving** side. Which partner serves is determined by their new score: even → first-listed partner, odd → second-listed partner. |

The "first-listed" / "second-listed" rule is just the order you typed the two players during setup. Most operators put the player who'll start as first server first.

### 5.3 Operator override

You can always override the auto-rotation. Tap a player's name on the scoring screen and pick someone else as the current server. The app accepts whatever you choose and continues rotating from there.

If you find yourself overriding more than once or twice per match, something is off — either the auto-rotation is wrong (let the scoring-app team know) or the operator is mistaken about who served. The auto-rotation has been tested against the BWF rules in every reasonable singles/doubles edge case.

---

## 6. Brackets and Standings

### 6.1 How the bracket builds

The **Bracket** tab is locked (grayed out, not clickable) until every group match in the tournament is complete. The moment the last group match finishes:

1. The app freezes the standings for each group.
2. It applies cross-group seeding (Group A's #1 plays Group B's #2, etc. — see §3.3).
3. It generates every quarterfinal / semifinal / final match.
4. The Bracket tab unlocks. The knockout matches are now scoreable.

You don't click "build bracket" — it's automatic. If a group match needs to be re-scored after the bracket has been built, see [§7.1 Wrong score](#71-wrong-score-in-a-completed-match).

### 6.2 As bracket matches finish, the bracket advances

- Quarterfinal winners auto-populate as semifinalists.
- Semifinal winners auto-populate as finalists.
- The final's winner is marked as the **tournament champion**.

Subsequent rounds become scoreable as soon as both feeder matches are complete. You don't have to do anything to advance the bracket.

### 6.3 What broadcast graphics see

Every state change — group match scored, bracket round advanced, champion crowned — is reflected in the `/api/wasp/bracket/{tournamentId}` endpoint within a second. If the graphics team has a bracket scene wired up, it updates in real time. See [§10 Wasp3D Integration](#10-wasp3d-integration).

---

## 7. Mistakes and Corrections

### 7.1 Wrong score (in a current match)

Press the **undo** button on the scoring screen. One press = undo the last rally and restore the previous server. Multiple presses = peel off multiple rallies.

If you've drifted by many points, undoing all of them is faster than re-creating the match. If you've drifted across a game boundary, undo also re-opens the previous game and lets you score into it again.

### 7.2 Wrong score (in a completed match)

Open the completed match from the Tournament screen. Press undo until the score reflects what actually happened on court. The match will re-mark itself as complete (or in-progress) automatically based on the current games-won totals.

If a bracket round was already built off a now-incorrect group result, scoring the group match correctly will not retroactively re-shuffle the bracket. Discuss with whoever's affected before manipulating completed matches — sometimes the right answer is "leave the recorded result, fix it in the official record."

### 7.3 Wrong starting server

Tap the player's name area on the scoring screen and pick the correct server. The app accepts the override and continues rotating from there. No further action required.

### 7.4 Wrong player name (typo, wrong country, wrong photo)

Two ways:

- **From the home screen.** Click the tournament's row to open it, then look for the **Edit** button. Update the player's fields, save. The change applies to every match they're in.
- **From any setup screen.** Type the player's name; if it matches an existing roster entry, you'll be offered the existing record with all their current fields. Edit those, save. The roster is updated and every reference picks up the change.

### 7.5 Wrong tournament name or format

From the home screen, click the tournament's row, then **Edit** (or the equivalent in the Tournament screen header). Update the name. Format and team count are also editable, but changing them on a tournament that already has matches in progress will trigger a confirmation — you may lose group structure or scoring data.

### 7.6 The whole tournament is wrong, start over

From the home screen, click the trash icon next to the tournament's row. Confirm. The tournament and all its matches are deleted. Players in the roster are preserved (they outlive any one tournament).

If you want to keep a JSON record before deleting, click the download icon on the same row first. That exports the entire tournament — every match, every score, every server — as a single JSON file you can keep alongside the tournament's official paperwork.

---

## 8. Backup and Recovery

### 8.1 Where the data lives

Everything is in the **scoring-output** folder, sitting next to the program (`badminton-tournament.exe`). Two files matter:

| File | What it is |
| --- | --- |
| `badminton.db` | Primary data. SQLite database. Every player, tournament, group, team, match, and score lives here. |
| `badminton-export.json` | Human-readable mirror of the database. Rebuilt automatically on every save. Useful for inspection, backup verification, or pulling data into another tool. |

You also might see `badminton.db-shm` and `badminton.db-wal` — these are SQLite's working files. They appear and disappear during normal operation; ignore them unless you're copying the database while the app is running, in which case copy all three together.

### 8.2 Backing up

Both `badminton.db` and `badminton-export.json` together = a complete backup. Treat them like any document file: copy them to a USB drive, a network share, OneDrive, whatever.

A reasonable backup rhythm: at the end of each tournament evening, copy the `scoring-output` folder somewhere off the operator machine. The files are small (KB to low MB) so the copy is instant.

### 8.3 Restoring

Replace the files in `scoring-output` with your backup copies, then start the app. On first read, it loads from `badminton.db`. The JSON file is a derived view — it's recreated automatically on the next save, so you don't have to copy it back if you only have the database.

If the database is missing but the JSON file is present, the app will detect the JSON file as legacy data and import it into a new database. So either file alone is enough to recover state.

### 8.4 Moving to a new machine

Copy the entire install folder (or just `scoring-output` if the program is already installed elsewhere). Start the app on the new machine. Your tournaments, players, photos, and history are all there.

---

## 9. Network Setup

By default the app binds to **127.0.0.1** — meaning only the machine running the app can connect to it. This is the right setting for single-operator use.

### 9.1 Sharing across multiple operator machines on the same LAN

If multiple operators need to score concurrently from different laptops:

1. Stop the app.
2. Open `config.json` (next to `badminton-tournament.exe`) in Notepad.
3. Change `"host": "127.0.0.1"` to `"host": "0.0.0.0"`. This tells the app to accept connections from any network interface.
4. Save and close.
5. Restart the app.
6. Allow the port through Windows Firewall the first time you do this. Windows pops up a prompt the first time something tries to connect from another machine — click **Allow access**. If you missed that prompt, open Windows Defender Firewall → Allowed apps → Allow another app → browse to `badminton-tournament.exe`.

Other machines on the LAN can now connect at `http://<operator-machine-IP>:3000` (or whatever port you set).

### 9.2 Concurrent scoring is safe

The app serializes every write through an in-process lock, so two operators scoring different matches at the same time can't step on each other. Two operators scoring **the same match** at the same time will produce whichever click landed last — coordinate offline.

### 9.3 Real-time updates across machines

When operator A scores a point, operator B's open scoreboard updates within a second (via SignalR). They don't have to refresh the page.

### 9.4 Security

There is no authentication. Don't expose the port to the public internet — keep it on the LAN. The default 127.0.0.1 binding ensures this is the case unless you actively open it up.

---

## 10. Wasp3D Integration

Broadcast graphics overlays (live scoreboard, "next on court" cards, bracket visualization, group standings, player intros) read live data from the scoring app over the network. The graphics team typically wires their Wasp3D scenes to a small set of pre-baked endpoints under `/api/wasp/`.

You don't need to do anything to enable this — the endpoints are always live. The graphics team simply points their scenes at `http://<your-ip>:<port>/api/wasp/...` and they get current data on demand.

### Photos and flags are shared

Player photos and country flags are the same files for the web UI and the broadcast graphics — there's no separate "operator copy" and "broadcast copy". The shared-drive paths in `config.json` (default `X:\Wasp3D\Textures\Players\` and `X:\Wasp3D\Textures\Flags\`) are read by both consumers. When you upload a player photo through the web UI, the bytes go to that shared drive; the next time anyone (operator on a tablet, broadcast scene on the rendering machine) loads that player, they see the new photo.

If you're working with a graphics team for the first time, point them at **`WASP3D-INTEGRATION.md`** in the install folder (or in this repo). It's their integration reference and answers every wiring question they're likely to have.

---

## 11. Troubleshooting

### 11.1 The server won't start

- **"Port already in use" / starts and immediately closes.** Another program is on port 3000. Either close the other program or change `port` in `config.json`. Common culprits: another instance of this app from earlier (check Task Manager for `badminton-tournament.exe` and end it), some development server, or skype/teams in older versions.
- **The console window flashes and disappears.** Open `start.bat` (next to the .exe) by editing it in Notepad — it should show the .exe failing. The most common cause is a wrong working directory; `start.bat` is supposed to `cd` into the install folder for you, but if you double-click the .exe directly it might fail to find `wwwroot` or `config.json`. Always launch via `start.bat`, not the .exe directly.

### 11.2 The browser shows "Site can't be reached"

- The server crashed. Check the console window — it should show an error. Restart with `start.bat`.
- Wrong URL. The app prints its own URL to the console window on startup; copy that into your browser.
- Firewall blocking (only relevant if you're connecting from a different machine — see [§9 Network Setup](#9-network-setup)).

### 11.3 A tournament I scored last week is missing

- Are you running on the same machine you scored it on? The data lives in the `scoring-output` folder next to the .exe. If you copied the .exe somewhere new without copying that folder, your data didn't come with you. See [§8.4 Moving to a new machine](#84-moving-to-a-new-machine).
- Is `scoring-output` even there? If not, the app probably wrote to a different location. Check whether you're running multiple installs — each has its own `scoring-output` next to its own .exe.

### 11.4 A match shows the wrong score

Open it and press undo until the score reflects reality. See [§7 Mistakes and Corrections](#7-mistakes-and-corrections).

If undo doesn't get you there (e.g. a clearly impossible state), open `badminton-export.json` in Notepad to see the raw data. If something looks corrupt and you have a backup, restore from backup. If you don't, take a copy of the file and reach out to the scoring-app team — these cases are rare and we'd want to see them.

### 11.5 The country dropdown is empty or wrong

The country list is built into the program. If a country you need is missing, that's a code change — let the scoring-app team know. The list is sorted alphabetically by country name; if your dropdown shows them in another order, you're on an old build (see the "About" / version display somewhere in the UI to confirm).

### 11.6 Player photos don't show on the broadcast graphics

- Photos in the operator UI are inline (stored alongside the player record). Photos on Wasp3D scenes read from a network drive (`X:\Wasp3D\Textures\Players\` by default). Operator-side photos and graphics-side photos are different files for different purposes.
- If the graphics team's overlay shows missing-texture squares for player photos, the file isn't in the network-drive folder. Either copy it there or let them know which player it is — they'll source it.

### 11.7 The app froze while scoring a long match

Refresh the browser tab. The scoreboard re-renders from the database in under a second. You don't lose any data — every action is saved as it happens.

If the **server** (the console window) appears frozen, restart with `start.bat`. Same recovery: data is on disk, the next launch picks up exactly where you left off.

---

## Quick reference

| I want to… | Where to go |
| --- | --- |
| Score a single match | Home → Quick Match |
| Run a 4–16 team tournament | Home → New Tournament |
| Change scoring rules per match | The rules picker on the setup screen |
| Fix a wrong score | Open the match → press undo |
| Edit a player's name or country | Open the tournament → Edit |
| Back up everything | Copy `scoring-output/` |
| Let other operators connect | Set `host: "0.0.0.0"` in `config.json` |
| Wire broadcast graphics | Hand the graphics team `WASP3D-INTEGRATION.md` |
| See every API endpoint | Visit `http://<host>:<port>/swagger` in a browser |

If something in this manual doesn't match what the app actually does, the app is the source of truth — and the manual needs an update. Let the scoring-app team know what you saw.
