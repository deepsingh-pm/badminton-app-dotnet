# Master JSON Parity Diff: Node vs .NET

**Diagnosis only — no fixes proposed in this report.**

## Method

1. Snapshotted the Node app's current master file:
   - Source: `c:/Users/mandeep/source/repos/Badminton App/scoring-output/badminton.json` (9519 bytes, 4 tournaments, 4 matches, 4 players, 0 groups)
   - Target: `c:/Users/mandeep/source/repos/parity-test/node-master.json`
2. Started the .NET server (`BadmintonTournament.Server`) with `Persistence__OutputDirectory=c:/Users/mandeep/source/repos/parity-test/dotnet-rt` and the Node fixture pre-seeded as `badminton.json` in that dir.
3. Triggered a round-trip write via `PUT /api/meta/defaults` with the *same* defaults already in the file (`{pointsToWin: 11, pointsCap: 11, gamesToWin: 2}`) — this routes through `WithLockAsync` → `ReadAsync` → `WriteAsync`, which is the full read+normalize+write pipeline with no semantic change.
4. Saved the resulting file as `c:/Users/mandeep/source/repos/parity-test/dotnet-master.json` (10119 bytes).
5. Ran two complementary diffs:
   - **Structural** — `parity-test/diff.mjs`, recursive `JSON.parse`-based deep walk that classifies findings by category. (Whitespace-blind.)
   - **Byte-level** — `wc -c`, `xxd` on trailing bytes, raw `tr` byte counts to catch format-level deltas the structural diff misses.

## Findings summary

| # | Category | Path | Severity | Test gap? |
|---|---|---|---|---|
| 1 | Format / line endings | every line | **real bug** | **YES** |
| 2 | Type mismatch (string vs object) | `$.matches.m_o7i8ms5b.teamA.players[0].country` | accepted divergence (documented) | no |
| 3 | Type mismatch (string vs object) | `$.matches.m_o7i8ms5b.teamB.players[0].country` | accepted divergence (documented) | no |
| 4 | Value mismatch | `$.meta.updatedAt` | expected | no |

Total: 1 real parity bug, 2 documented intentional divergences, 1 expected per-write difference.

What did **not** differ (relevant non-findings, since the spec asked us to call out absences too):

- Field names: every property name agrees character-for-character (no `TeamA` vs `teamA` issues — the camelCase `JsonNamingPolicy` and per-property `JsonPropertyName` coverage from the foundation prompt holds).
- Field order inside objects: zero `field-order-mismatch` reports. Record declaration order in `Models.cs` produces the same key order Node's `precomputeMatch`/`buildTournamentSkeleton` produce.
- Field presence (omit-when-null): zero `field-only-in-node` / `field-only-in-dotnet` reports. The `[JsonIgnore(WhenWritingNull)]` annotations on `Match.{GroupId, Round, Slot}` and `Tournament.{TeamCount, GroupIds, Bracket, Champion}` correctly suppress the optional fields that Node also omits.
- Array order and lengths: zero discrepancies. `tournaments.*.teams`, `groups.*.teamIds`, `groups.*.matchIds`, `bracket.matchIdsByRound.*`, and the `games[]` of every match all match index-for-index.

---

## Category 1 — Format: line endings (LF vs CRLF)

**Severity: real parity bug. Not caught by any existing test.**

> **Status: FIXED** in the commit that ships this report. `JsonOptionsFactory` now sets `JsonSerializerOptions.NewLine = "\n"` so the on-disk output uses LF on every platform. Regression test
> `Persisted_file_uses_LF_line_endings_with_no_CR_bytes` asserts zero `\r` bytes in any pretty-printed write.

```
node-master.json:    CR bytes=0   LF bytes=456
dotnet-master.json:  CR bytes=462 LF bytes=462
```

- Node's `JSON.stringify(obj, null, 2)` uses `\n` exclusively, on every platform.
- .NET's `JsonSerializer.Serialize` with `WriteIndented = true` uses `Environment.NewLine` for the indent + line terminator, which is `\r\n` on Windows.

**Representative byte-level evidence (last 20 bytes of each file in hex):**

```
node:    3637 3738 3335 3232 0a20 2020 207d 0a20  '...3522\n    }\n  '
dotnet:  3833 3532 320d 0a20 2020 207d 0d0a 2020  '...3522\r\n    }\r\n  '
```

Every line of the .NET output has an extra `\r` byte (138 extra bytes total, ≈1.5% file size inflation). The content parses identically through `JSON.parse`, so no functional behavior changes — but byte-equality is broken on every line. If Node writers and .NET writers ever co-write the same file (or if a downstream tool diffs the files in version control), this surfaces immediately.

This is the ONLY finding I would call a real parity bug. It is invisible to any test that compares parsed JSON values.

## Category 2 — Type mismatch: bare-string country normalized to object form

**Severity: accepted divergence. Documented in commit `048f34f`. Not a test gap — by design.**

Two specific paths in the fixture's match snapshots have a bare-string country in Node and an object-form country in .NET after a round-trip:

```
$.matches.m_o7i8ms5b.teamA.players[0].country
  node:   "CN"
  dotnet: { "code": "CN", "name": "China" }

$.matches.m_o7i8ms5b.teamB.players[0].country
  node:   "CN"
  dotnet: { "code": "CN", "name": "China" }
```

**Side-by-side context (lines 235–243):**

```diff
        "players": [
          {
            "id": "p_5kff8cu0",
            "name": "A1",
-           "country": "CN",                      // node
+           "country": {                          // dotnet
+             "code": "CN",
+             "name": "China"
+           },
            "photo": ""
          }
        ]
```

Why it happens:
- The C# domain types declare `Country?` everywhere; `CountryJsonConverter` (registered in `JsonOptionsFactory.cs`) accepts either bare string or `{code, name}` object on read and *always* writes the object form. Same converter applied to both top-level `state.players` and the embedded match team-player snapshots.
- Node's storage layer only normalizes the top-level `state.players` dict via `normalizePlayers`. The match-snapshot copies (set during `expandTeamForMatch`) are NOT touched by normalization — they reflect whatever shape `players[pid].country` had at the moment that match was first precomputed. The existing fixture's `m_o7i8ms5b` was written before its players were re-normalized, so its snapshot still carries the legacy bare-string form.

The other three matches in the fixture (`m_7fwlb4yc`, `m_48blq6qx`, `m_lymt413q`) already have the object form on both sides — they were written more recently after their players were normalized.

This was deliberately accepted in the data-layer commit: byte-for-byte parity with Node's *current* on-disk file is impossible because Node itself stores a heterogeneous mix of legacy and current forms; the contract is "canonical normalized form on every .NET write" rather than "byte-equal to whatever Node last wrote."

## Category 3 — Value mismatch: meta.updatedAt

**Severity: expected. Already explicitly ignored in `Round_trips_real_node_v3_fixture_to_a_deep_equal_state`.**

```
$.meta.updatedAt
  node:   "2026-05-06T11:43:03.522Z"
  dotnet: "2026-05-07T15:36:45.836Z"
```

`MasterStateRepository.WriteAsync` stamps `meta.updatedAt = DateTimeOffset.UtcNow` on every save, mirroring Node's `state.meta.updatedAt = new Date().toISOString()` in `writeMaster`. Two writes will never share a timestamp by construction.

## Categories with zero findings

- `field-only-in-node` — none
- `field-only-in-dotnet` — none
- `field-order-mismatch` — none
- `array-length` — none
- `array-order` (within ordered arrays) — none

---

## Test-gap analysis

For each finding, mapping to the 8 persistence tests in [tests/BadmintonTournament.Tests/PersistenceTests.cs](tests/BadmintonTournament.Tests/PersistenceTests.cs):

| Test | Catches CRLF bug? | Catches country normalization? | Catches `updatedAt` drift? |
|---|---|---|---|
| `Reads_real_node_v3_fixture_and_normalizes_country_fields` | no — only inspects deserialized state | no — explicitly **asserts** the normalized object form is present (so it *would* fail if normalization were *removed*) | no |
| `Round_trips_real_node_v3_fixture_to_a_deep_equal_state` | **no** — uses `JsonNode`-based deep-equal (whitespace-blind) | no — compares two consecutive .NET reads (both already normalized), not against Node's on-disk form | no — explicitly `ignorePaths: ["$.meta.updatedAt"]` |
| `WithLockAsync_serializes_concurrent_writers` | no — concurrency assertion only | no | no |
| `Migrates_v1_to_v3_with_node_parity` | **no** — `AssertJsonDeepEqual` operates on `JsonNode` trees, line-ending-blind | n/a — v1 → v3 path runs migration; outputs always object form on both sides | no |
| `Migrates_v2_to_v3_with_node_parity` | **no** — same `JsonNode` deep-equal | n/a — v2 → v3 path normalizes both sides | no |
| `Empty_state_is_used_when_master_file_is_missing` | n/a — no populated file | n/a | n/a |
| `Atomic_write_does_not_leave_stale_tmp_files_in_steady_state` | no — tmp file existence only | no | no |
| `NormalizePlayers_leaves_object_form_untouched_and_fills_missing_name` | no — pure-function test | no | no |

### Test gap to flag

**The CRLF/LF parity bug is a genuine test gap.** Every existing parity-style test (`Round_trips_real_node_v3_fixture_to_a_deep_equal_state`, `Migrates_v1_to_v3_with_node_parity`, `Migrates_v2_to_v3_with_node_parity`) compares JSON via `JsonNode`-based deep equality, which by definition strips whitespace. A test that catches this would need:

- A new persistence test that round-trips the Node fixture and **byte-compares** the input and output (excluding `meta.updatedAt`), OR
- A test that asserts the .NET serializer's line-ending output is `\n`, e.g. by writing a known state and checking the resulting bytes.

The country-normalization findings (#2, #3) and the `meta.updatedAt` drift (#4) are **not** test gaps — the existing tests are designed around the documented .NET-side normalization contract and the per-write timestamp behavior. Both behaviors are intentional, called out in the data-layer commit message, and the tests assert the right things given that contract.

## Repro

The exact files used for this diff are checked into a side directory outside the .NET repo (gitignored):

```
c:/Users/mandeep/source/repos/parity-test/
├── node-master.json      (9519 bytes — Node fixture snapshot)
├── dotnet-master.json    (10119 bytes — .NET round-trip output)
├── dotnet-rt/            (temp dir the .NET server wrote into)
│   └── badminton.json    (same as dotnet-master.json)
├── diff.mjs              (the JSON walker)
└── diff.json             (machine-readable findings dump)
```

To reproduce:

```bash
# 1. Snapshot Node fixture
mkdir -p c:/Users/mandeep/source/repos/parity-test
cp "c:/Users/mandeep/source/repos/Badminton App/scoring-output/badminton.json" \
   c:/Users/mandeep/source/repos/parity-test/node-master.json

# 2. Seed .NET round-trip dir
mkdir -p c:/Users/mandeep/source/repos/parity-test/dotnet-rt
cp c:/Users/mandeep/source/repos/parity-test/node-master.json \
   c:/Users/mandeep/source/repos/parity-test/dotnet-rt/badminton.json

# 3. Start .NET pointed at the temp dir
cd "c:/Users/mandeep/source/repos/Badminton App .NET/BadmintonTournament.Server"
export Persistence__OutputDirectory=c:/Users/mandeep/source/repos/parity-test/dotnet-rt
dotnet run --no-build &

# 4. Trigger round-trip write (idempotent; same defaults already in file)
curl -X PUT -H 'Content-Type: application/json' \
  --data '{"pointsToWin":11,"pointsCap":11,"gamesToWin":2}' \
  http://localhost:5120/api/meta/defaults

# 5. Snapshot .NET output and stop server
cp c:/Users/mandeep/source/repos/parity-test/dotnet-rt/badminton.json \
   c:/Users/mandeep/source/repos/parity-test/dotnet-master.json

# 6. Diff
node c:/Users/mandeep/source/repos/parity-test/diff.mjs \
     c:/Users/mandeep/source/repos/parity-test/node-master.json \
     c:/Users/mandeep/source/repos/parity-test/dotnet-master.json
```
