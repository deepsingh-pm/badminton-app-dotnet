using Microsoft.Data.Sqlite;

namespace BadmintonTournament.Server.Persistence;

// Writes a derived, read-only SQLite view of the master state. JSON is the
// source of truth; this file is regenerated from scratch on every
// successful write so SQL scenes (Wasp3D ODBC, ad-hoc analytical queries)
// can bind without parsing JSON.
//
// Schema is intentionally denormalized for query, not for storage —
// matches join through tournamentId, but team labels and country codes
// are duplicated onto Matches rows so a single SELECT can render a
// scoreboard row without joining six tables.
//
// The file is rebuilt in full on each call: DROP + CREATE + INSERT inside
// a single transaction, written to <path>.tmp.<pid>.<ms>, then renamed
// over the live file with File.Move so a partial write can never produce
// a half-populated DB visible to readers.
//
// ============================================================================
// Schema overview
// ============================================================================
//
//   Players(id PK, name, countryCode, countryName, photo, createdAt)
//     idx countryCode
//
//   Tournaments(id PK, name, type, format, status, teamCount,
//               championTeamId, championLabel,
//               createdAt, updatedAt, completedAt)
//
//   Matches(id PK, tournamentId, tournamentName, stage, stageLabel,
//           groupId, round, slot,
//           teamAId, teamALabel, teamACountry,
//           teamBId, teamBLabel, teamBCountry,
//           gamesWonA, gamesWonB,
//           complete, winnerTeamId, winnerLabel,
//           servingPlayerId, servingTeamId,
//           createdAt, updatedAt, completedAt)
//     idx tournamentId, complete, stage, winnerTeamId
//
//   Games(matchId, gameIndex, scoreA, scoreB, winner)
//     PK (matchId, gameIndex), idx matchId
//
//   Teams(id, tournamentId, label, seed, country)
//     PK (id, tournamentId)
//
//   TeamPlayers(teamId, playerId, playerName)
//
// `completedAt` is heuristic — the master state has no explicit completion
// timestamp, so we use updatedAt when complete=1 / status='complete', else
// NULL. Good enough for "matches finished today" style queries.
public static class SqliteExporter
{
    private const string SchemaDdl = """
        DROP TABLE IF EXISTS Games;
        DROP TABLE IF EXISTS Matches;
        DROP TABLE IF EXISTS TeamPlayers;
        DROP TABLE IF EXISTS Teams;
        DROP TABLE IF EXISTS Tournaments;
        DROP TABLE IF EXISTS Players;

        CREATE TABLE Players (
          id          TEXT PRIMARY KEY,
          name        TEXT NOT NULL,
          countryCode TEXT,
          countryName TEXT,
          photo       TEXT,
          createdAt   TEXT
        );
        CREATE INDEX idx_players_countryCode ON Players(countryCode);

        CREATE TABLE Tournaments (
          id              TEXT PRIMARY KEY,
          name            TEXT NOT NULL,
          type            TEXT,
          format          TEXT,
          status          TEXT,
          teamCount       INTEGER,
          championTeamId  TEXT,
          championLabel   TEXT,
          createdAt       INTEGER,
          updatedAt       INTEGER,
          completedAt     INTEGER
        );

        CREATE TABLE Matches (
          id              TEXT PRIMARY KEY,
          tournamentId    TEXT NOT NULL,
          tournamentName  TEXT,
          stage           TEXT,
          stageLabel      TEXT,
          groupId         TEXT,
          round           TEXT,
          slot            INTEGER,
          teamAId         TEXT,
          teamALabel      TEXT,
          teamACountry    TEXT,
          teamBId         TEXT,
          teamBLabel      TEXT,
          teamBCountry    TEXT,
          gamesWonA       INTEGER,
          gamesWonB       INTEGER,
          complete        INTEGER,
          winnerTeamId    TEXT,
          winnerLabel     TEXT,
          servingPlayerId TEXT,
          servingTeamId   TEXT,
          createdAt       INTEGER,
          updatedAt       INTEGER,
          completedAt     INTEGER
        );
        CREATE INDEX idx_matches_tournament  ON Matches(tournamentId);
        CREATE INDEX idx_matches_complete    ON Matches(complete);
        CREATE INDEX idx_matches_stage       ON Matches(stage);
        CREATE INDEX idx_matches_winner      ON Matches(winnerTeamId);

        CREATE TABLE Games (
          matchId   TEXT NOT NULL,
          gameIndex INTEGER NOT NULL,
          scoreA    INTEGER NOT NULL,
          scoreB    INTEGER NOT NULL,
          winner    TEXT,
          PRIMARY KEY (matchId, gameIndex)
        );
        CREATE INDEX idx_games_match ON Games(matchId);

        CREATE TABLE Teams (
          id           TEXT NOT NULL,
          tournamentId TEXT NOT NULL,
          label        TEXT,
          seed         INTEGER,
          country      TEXT,
          PRIMARY KEY (id, tournamentId)
        );

        CREATE TABLE TeamPlayers (
          teamId     TEXT NOT NULL,
          playerId   TEXT,
          playerName TEXT
        );
        CREATE INDEX idx_teamplayers_team ON TeamPlayers(teamId);
        """;

    public static async Task ExportAsync(MasterState state, string dbPath, CancellationToken ct = default)
    {
        var dir = Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        // Write through a sibling tmp file so the live DB is never visible
        // half-populated. Pid + ms in the suffix lets concurrent processes
        // export to the same dir without colliding (the in-process repo
        // lock already serialises writes within one process).
        var tmpPath = $"{dbPath}.tmp.{Environment.ProcessId}.{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
        if (File.Exists(tmpPath)) File.Delete(tmpPath);

        try
        {
            var connStr = new SqliteConnectionStringBuilder
            {
                DataSource = tmpPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
            }.ToString();

            // Connection MUST be fully disposed before File.Move, otherwise
            // Windows holds the file lock and the rename fails.
            await using (var conn = new SqliteConnection(connStr))
            {
                await conn.OpenAsync(ct);
                await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);

                await ExecAsync(conn, tx, SchemaDdl, ct);
                await InsertPlayersAsync(conn, tx, state, ct);
                await InsertTournamentsAsync(conn, tx, state, ct);
                await InsertTeamsAsync(conn, tx, state, ct);
                await InsertTeamPlayersAsync(conn, tx, state, ct);
                await InsertMatchesAsync(conn, tx, state, ct);
                await InsertGamesAsync(conn, tx, state, ct);

                await tx.CommitAsync(ct);
            }
            // Pool dispose is async-safe but the file handle is released
            // synchronously when the connection is disposed; explicit
            // ClearPool guards against connection-pool reuse holding it.
            SqliteConnection.ClearAllPools();

            File.Move(tmpPath, dbPath, overwrite: true);
        }
        catch
        {
            // Best effort — leave a clean filesystem behind even on failure
            // so the next export's tmp suffix is fresh.
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { /* ignore */ }
            throw;
        }
    }

    // --------------- inserts ---------------

    private static async Task InsertPlayersAsync(SqliteConnection conn, SqliteTransaction tx, MasterState state, CancellationToken ct)
    {
        const string sql = "INSERT INTO Players (id, name, countryCode, countryName, photo, createdAt) VALUES ($id, $name, $cc, $cn, $photo, $created)";
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        var pId = cmd.Parameters.Add("$id", SqliteType.Text);
        var pName = cmd.Parameters.Add("$name", SqliteType.Text);
        var pCc = cmd.Parameters.Add("$cc", SqliteType.Text);
        var pCn = cmd.Parameters.Add("$cn", SqliteType.Text);
        var pPhoto = cmd.Parameters.Add("$photo", SqliteType.Text);
        var pCreated = cmd.Parameters.Add("$created", SqliteType.Text);

        foreach (var (id, p) in state.Players)
        {
            pId.Value = id;
            pName.Value = p.Name;
            pCc.Value = (object?)p.Country?.Code ?? DBNull.Value;
            pCn.Value = (object?)p.Country?.Name ?? DBNull.Value;
            pPhoto.Value = (object?)p.Photo ?? DBNull.Value;
            pCreated.Value = (object?)p.CreatedAt ?? DBNull.Value;
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static async Task InsertTournamentsAsync(SqliteConnection conn, SqliteTransaction tx, MasterState state, CancellationToken ct)
    {
        const string sql = """
            INSERT INTO Tournaments
              (id, name, type, format, status, teamCount, championTeamId, championLabel, createdAt, updatedAt, completedAt)
            VALUES
              ($id, $name, $type, $format, $status, $tc, $champId, $champLabel, $created, $updated, $completed)
            """;
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        var pId = cmd.Parameters.Add("$id", SqliteType.Text);
        var pName = cmd.Parameters.Add("$name", SqliteType.Text);
        var pType = cmd.Parameters.Add("$type", SqliteType.Text);
        var pFormat = cmd.Parameters.Add("$format", SqliteType.Text);
        var pStatus = cmd.Parameters.Add("$status", SqliteType.Text);
        var pTc = cmd.Parameters.Add("$tc", SqliteType.Integer);
        var pChampId = cmd.Parameters.Add("$champId", SqliteType.Text);
        var pChampLabel = cmd.Parameters.Add("$champLabel", SqliteType.Text);
        var pCreated = cmd.Parameters.Add("$created", SqliteType.Integer);
        var pUpdated = cmd.Parameters.Add("$updated", SqliteType.Integer);
        var pCompleted = cmd.Parameters.Add("$completed", SqliteType.Integer);

        foreach (var (id, t) in state.Tournaments)
        {
            pId.Value = id;
            pName.Value = t.Name;
            pType.Value = (object?)t.Type ?? DBNull.Value;
            pFormat.Value = (object?)t.Format ?? DBNull.Value;
            pStatus.Value = (object?)t.Status ?? DBNull.Value;
            pTc.Value = (object?)t.TeamCount ?? DBNull.Value;
            pChampId.Value = (object?)t.Champion?.TeamId ?? DBNull.Value;
            pChampLabel.Value = (object?)t.Champion?.Label ?? DBNull.Value;
            pCreated.Value = (object?)t.CreatedAt ?? DBNull.Value;
            pUpdated.Value = (object?)t.UpdatedAt ?? DBNull.Value;
            // Heuristic: the master state has no explicit tournament-completion
            // timestamp; updatedAt at the moment the status flipped to
            // 'complete' is the closest proxy.
            pCompleted.Value = t.Status == "complete" && t.UpdatedAt.HasValue
                ? (object)t.UpdatedAt.Value
                : DBNull.Value;
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static async Task InsertTeamsAsync(SqliteConnection conn, SqliteTransaction tx, MasterState state, CancellationToken ct)
    {
        const string sql = "INSERT INTO Teams (id, tournamentId, label, seed, country) VALUES ($id, $tid, $label, $seed, $country)";
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        var pId = cmd.Parameters.Add("$id", SqliteType.Text);
        var pTid = cmd.Parameters.Add("$tid", SqliteType.Text);
        var pLabel = cmd.Parameters.Add("$label", SqliteType.Text);
        var pSeed = cmd.Parameters.Add("$seed", SqliteType.Integer);
        var pCountry = cmd.Parameters.Add("$country", SqliteType.Text);

        foreach (var (tid, t) in state.Tournaments)
        {
            foreach (var team in t.Teams)
            {
                pId.Value = team.Id;
                pTid.Value = tid;
                pLabel.Value = (object?)team.Label ?? DBNull.Value;
                pSeed.Value = (object?)team.Seed ?? DBNull.Value;
                // Country derived from any match where this team appears —
                // same logic the standings view uses, so the SQLite shape
                // matches what an analytical scene would expect.
                pCountry.Value = (object?)TeamCountryCode(team.Id, state) ?? DBNull.Value;
                await cmd.ExecuteNonQueryAsync(ct);
            }
        }
    }

    private static async Task InsertTeamPlayersAsync(SqliteConnection conn, SqliteTransaction tx, MasterState state, CancellationToken ct)
    {
        const string sql = "INSERT INTO TeamPlayers (teamId, playerId, playerName) VALUES ($tid, $pid, $pname)";
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        var pTid = cmd.Parameters.Add("$tid", SqliteType.Text);
        var pPid = cmd.Parameters.Add("$pid", SqliteType.Text);
        var pPname = cmd.Parameters.Add("$pname", SqliteType.Text);

        foreach (var t in state.Tournaments.Values)
        {
            foreach (var team in t.Teams)
            {
                var ids = team.PlayerIds;
                var names = team.PlayerNames;
                var n = Math.Max(ids.Count, names.Count);
                for (int i = 0; i < n; i++)
                {
                    pTid.Value = team.Id;
                    pPid.Value = i < ids.Count ? (object)ids[i] : DBNull.Value;
                    pPname.Value = i < names.Count ? (object)names[i] : DBNull.Value;
                    await cmd.ExecuteNonQueryAsync(ct);
                }
            }
        }
    }

    private static async Task InsertMatchesAsync(SqliteConnection conn, SqliteTransaction tx, MasterState state, CancellationToken ct)
    {
        const string sql = """
            INSERT INTO Matches
              (id, tournamentId, tournamentName, stage, stageLabel, groupId, round, slot,
               teamAId, teamALabel, teamACountry,
               teamBId, teamBLabel, teamBCountry,
               gamesWonA, gamesWonB,
               complete, winnerTeamId, winnerLabel,
               servingPlayerId, servingTeamId,
               createdAt, updatedAt, completedAt)
            VALUES
              ($id, $tid, $tname, $stage, $stageLabel, $groupId, $round, $slot,
               $aId, $aLabel, $aCountry,
               $bId, $bLabel, $bCountry,
               $gwA, $gwB,
               $complete, $winnerTid, $winnerLabel,
               $servingPid, $servingTid,
               $created, $updated, $completed)
            """;
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        var p = new Dictionary<string, SqliteParameter>();
        foreach (var (name, type) in new (string, SqliteType)[]
        {
            ("$id", SqliteType.Text), ("$tid", SqliteType.Text), ("$tname", SqliteType.Text),
            ("$stage", SqliteType.Text), ("$stageLabel", SqliteType.Text),
            ("$groupId", SqliteType.Text), ("$round", SqliteType.Text), ("$slot", SqliteType.Integer),
            ("$aId", SqliteType.Text), ("$aLabel", SqliteType.Text), ("$aCountry", SqliteType.Text),
            ("$bId", SqliteType.Text), ("$bLabel", SqliteType.Text), ("$bCountry", SqliteType.Text),
            ("$gwA", SqliteType.Integer), ("$gwB", SqliteType.Integer),
            ("$complete", SqliteType.Integer), ("$winnerTid", SqliteType.Text), ("$winnerLabel", SqliteType.Text),
            ("$servingPid", SqliteType.Text), ("$servingTid", SqliteType.Text),
            ("$created", SqliteType.Integer), ("$updated", SqliteType.Integer), ("$completed", SqliteType.Integer),
        })
        {
            p[name] = cmd.Parameters.Add(name, type);
        }

        foreach (var m in state.Matches.Values)
        {
            var aShared = WaspViews.TeamSharedCountry(m.TeamA);
            var bShared = WaspViews.TeamSharedCountry(m.TeamB);
            var servingTid = ResolveServingSide(m);

            p["$id"].Value = m.Id;
            p["$tid"].Value = m.TournamentId;
            p["$tname"].Value = (object?)m.TournamentName ?? DBNull.Value;
            p["$stage"].Value = m.Stage;
            p["$stageLabel"].Value = (object?)m.StageLabel ?? DBNull.Value;
            p["$groupId"].Value = (object?)m.GroupId ?? DBNull.Value;
            p["$round"].Value = (object?)m.Round ?? DBNull.Value;
            p["$slot"].Value = (object?)m.Slot ?? DBNull.Value;
            p["$aId"].Value = (object?)m.TeamA?.Id ?? DBNull.Value;
            p["$aLabel"].Value = (object?)m.TeamA?.Label ?? DBNull.Value;
            p["$aCountry"].Value = (object?)aShared?.Code ?? DBNull.Value;
            p["$bId"].Value = (object?)m.TeamB?.Id ?? DBNull.Value;
            p["$bLabel"].Value = (object?)m.TeamB?.Label ?? DBNull.Value;
            p["$bCountry"].Value = (object?)bShared?.Code ?? DBNull.Value;
            p["$gwA"].Value = m.GamesWonA;
            p["$gwB"].Value = m.GamesWonB;
            p["$complete"].Value = m.Complete ? 1 : 0;
            p["$winnerTid"].Value = (object?)m.WinnerTeamId ?? DBNull.Value;
            p["$winnerLabel"].Value = (object?)m.WinnerLabel ?? DBNull.Value;
            p["$servingPid"].Value = (object?)m.ServingPlayerId ?? DBNull.Value;
            p["$servingTid"].Value = string.IsNullOrEmpty(servingTid) ? (object)DBNull.Value : servingTid;
            p["$created"].Value = m.CreatedAt;
            p["$updated"].Value = m.UpdatedAt;
            p["$completed"].Value = m.Complete ? (object)m.UpdatedAt : DBNull.Value;
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static async Task InsertGamesAsync(SqliteConnection conn, SqliteTransaction tx, MasterState state, CancellationToken ct)
    {
        const string sql = "INSERT INTO Games (matchId, gameIndex, scoreA, scoreB, winner) VALUES ($mid, $idx, $sa, $sb, $w)";
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        var pMid = cmd.Parameters.Add("$mid", SqliteType.Text);
        var pIdx = cmd.Parameters.Add("$idx", SqliteType.Integer);
        var pSa = cmd.Parameters.Add("$sa", SqliteType.Integer);
        var pSb = cmd.Parameters.Add("$sb", SqliteType.Integer);
        var pW = cmd.Parameters.Add("$w", SqliteType.Text);

        foreach (var m in state.Matches.Values)
        {
            for (int i = 0; i < m.Games.Count; i++)
            {
                var g = m.Games[i];
                pMid.Value = m.Id;
                pIdx.Value = i;
                pSa.Value = g.ScoreA;
                pSb.Value = g.ScoreB;
                pW.Value = (object?)g.Winner ?? DBNull.Value;
                await cmd.ExecuteNonQueryAsync(ct);
            }
        }
    }

    // --------------- helpers ---------------

    private static async Task ExecAsync(SqliteConnection conn, SqliteTransaction tx, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // Walks state.Matches looking for the first match where this team
    // appears, then returns the shared-country code (or null when the
    // team is mixed-country / has no expanded snapshot yet).
    private static string? TeamCountryCode(string teamId, MasterState state)
    {
        foreach (var m in state.Matches.Values)
        {
            MatchTeam? side = m.TeamA?.Id == teamId ? m.TeamA : m.TeamB?.Id == teamId ? m.TeamB : null;
            if (side is null) continue;
            var shared = WaspViews.TeamSharedCountry(side);
            return shared?.Code;
        }
        return null;
    }

    // 'A' / 'B' / null. Same resolution the wasp current-match view does,
    // duplicated here so the export is self-contained.
    private static string? ResolveServingSide(Match m)
    {
        var sid = m.ServingPlayerId;
        if (string.IsNullOrEmpty(sid)) return null;
        if (m.TeamA?.Players.Any(p => p.Id == sid) == true) return "A";
        if (m.TeamB?.Players.Any(p => p.Id == sid) == true) return "B";
        return null;
    }
}
