using BadmintonTournament.Server.Persistence;
using Microsoft.Data.Sqlite;

namespace BadmintonTournament.Tests;

// Confirms the derived SQLite view stays in sync with the JSON master.
// JSON is authoritative; the SQLite file is regenerated on every successful
// write. These tests drive WriteAsync directly (no HTTP) so the assertions
// can target the exporter's output without any debounce or refetch noise.
public class SqliteExportTests
{
    private static string MakeTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "BadmintonTournament.SqliteTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static MasterStateRepository BuildRepo(string outputDir, bool enableSqliteExport = true)
    {
        var options = new PersistenceOptions
        {
            OutputDirectory = outputDir,
            MasterFilename = "badminton.json",
            SqliteExportFilename = "badminton-export.db",
            PrettyPrint = true,
            EnableSqliteExport = enableSqliteExport,
        };
        return new MasterStateRepository(options, contentRootPath: outputDir, nowMs: () => 1778100000000L);
    }

    private static SqliteConnection OpenReadOnly(string dbPath)
    {
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadOnly,
        }.ToString());
        conn.Open();
        return conn;
    }

    private static long Scalar(SqliteConnection conn, string sql, params (string name, object? value)[] parameters)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private static MasterState SeedSampleState()
    {
        // Simple but realistic: two players, one tournament, one team for
        // each player, one in-progress match between them. Touches every
        // table.
        var teamA = new Team("tm_a", 1, "Alpha", new List<string> { "p_a" }, new List<string> { "Alpha" });
        var teamB = new Team("tm_b", 2, "Beta",  new List<string> { "p_b" }, new List<string> { "Beta"  });
        var match = new Match
        {
            Id = "m_x",
            TournamentId = "trn_x",
            TournamentName = "Sql Export Test",
            Stage = "dayMatch",
            StageLabel = "Quick Match",
            TeamA = new MatchTeam("tm_a", "Alpha", 1, new()
            {
                new TeamPlayer("p_a", "Alpha", new Country("IN", "India"), ""),
            }),
            TeamB = new MatchTeam("tm_b", "Beta", 2, new()
            {
                new TeamPlayer("p_b", "Beta", new Country("CN", "China"), ""),
            }),
            Games = new() { new Game(11, 7, null) { Servers = new() { "p_a", "p_a", "p_b" } } },
            CurrentGame = new CurrentGame(0, 11, 7),
            GamesWonA = 0, GamesWonB = 0, Complete = false,
            WinnerTeamId = null, WinnerLabel = null,
            ServingPlayerId = "p_a",
            CreatedAt = 1700000000000L,
            UpdatedAt = 1700000000050L,
        };
        return MasterStateRepository.EmptyState() with
        {
            Players = new Dictionary<string, Player>
            {
                ["p_a"] = new Player("p_a", "Alpha", new Country("IN", "India"), "", "2026-01-01T00:00:00.000Z"),
                ["p_b"] = new Player("p_b", "Beta",  new Country("CN", "China"), "", "2026-01-01T00:00:00.000Z"),
            },
            Tournaments = new Dictionary<string, Tournament>
            {
                ["trn_x"] = new Tournament
                {
                    Id = "trn_x", Name = "Sql Export Test",
                    Type = "dayMatch", Format = "singles", Status = "live",
                    Rules = new Rules(21, 30, 2),
                    Teams = new() { teamA, teamB },
                    MatchIds = new() { "m_x" },
                    CreatedAt = 1700000000000L,
                    UpdatedAt = 1700000000050L,
                },
            },
            Matches = new Dictionary<string, Match>
            {
                ["m_x"] = match,
            },
        };
    }

    [Fact]
    public async Task Sqlite_export_file_is_created_after_a_write()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);
        await repo.WriteAsync(SeedSampleState());

        Assert.True(File.Exists(repo.SqliteExportPath), $"missing: {repo.SqliteExportPath}");
        Assert.True(File.Exists(repo.MasterFilePath));
    }

    [Fact]
    public async Task Sqlite_export_disabled_via_config_does_not_create_a_db_file()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir, enableSqliteExport: false);
        await repo.WriteAsync(SeedSampleState());

        Assert.False(File.Exists(repo.SqliteExportPath));
        // JSON write still succeeded — that's the contract.
        Assert.True(File.Exists(repo.MasterFilePath));
    }

    [Fact]
    public async Task Sqlite_export_populates_every_table_for_a_simple_state()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);
        await repo.WriteAsync(SeedSampleState());

        using var conn = OpenReadOnly(repo.SqliteExportPath);
        Assert.Equal(2, Scalar(conn, "SELECT COUNT(*) FROM Players"));
        Assert.Equal(1, Scalar(conn, "SELECT COUNT(*) FROM Tournaments"));
        Assert.Equal(2, Scalar(conn, "SELECT COUNT(*) FROM Teams"));
        Assert.Equal(2, Scalar(conn, "SELECT COUNT(*) FROM TeamPlayers"));
        Assert.Equal(1, Scalar(conn, "SELECT COUNT(*) FROM Matches"));
        Assert.Equal(1, Scalar(conn, "SELECT COUNT(*) FROM Games"));
    }

    [Fact]
    public async Task Sqlite_export_match_row_has_all_expected_fields_populated()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);
        await repo.WriteAsync(SeedSampleState());

        using var conn = OpenReadOnly(repo.SqliteExportPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, tournamentId, tournamentName, stage, teamAId, teamALabel, teamACountry, teamBId, teamBLabel, teamBCountry, complete, servingPlayerId, servingTeamId, createdAt, updatedAt, completedAt FROM Matches WHERE tournamentId = $tid";
        cmd.Parameters.AddWithValue("$tid", "trn_x");
        using var rdr = cmd.ExecuteReader();

        Assert.True(rdr.Read());
        Assert.Equal("m_x", rdr.GetString(0));
        Assert.Equal("trn_x", rdr.GetString(1));
        Assert.Equal("Sql Export Test", rdr.GetString(2));
        Assert.Equal("dayMatch", rdr.GetString(3));
        Assert.Equal("tm_a", rdr.GetString(4));
        Assert.Equal("Alpha", rdr.GetString(5));
        Assert.Equal("IN", rdr.GetString(6));
        Assert.Equal("tm_b", rdr.GetString(7));
        Assert.Equal("Beta", rdr.GetString(8));
        Assert.Equal("CN", rdr.GetString(9));
        Assert.Equal(0L, rdr.GetInt64(10));            // complete
        Assert.Equal("p_a", rdr.GetString(11));        // servingPlayerId
        Assert.Equal("A", rdr.GetString(12));          // servingTeamId
        Assert.Equal(1700000000000L, rdr.GetInt64(13));
        Assert.Equal(1700000000050L, rdr.GetInt64(14));
        Assert.True(rdr.IsDBNull(15));                 // completedAt — NULL when complete=0

        Assert.False(rdr.Read());
    }

    [Fact]
    public async Task Sqlite_export_completedAt_is_set_for_complete_matches_and_tournaments()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);
        var seeded = SeedSampleState();
        // Mutate to a complete match + complete tournament.
        var m = seeded.Matches["m_x"] with
        {
            Games = new() { new Game(21, 12, "teamA") { Servers = new() { "p_a" } }, new Game(21, 15, "teamA") { Servers = new() { "p_a" } } },
            GamesWonA = 2, GamesWonB = 0, Complete = true,
            WinnerTeamId = "tm_a", WinnerLabel = "Alpha",
            UpdatedAt = 1700000000099L,
        };
        var t = seeded.Tournaments["trn_x"] with { Status = "complete", UpdatedAt = 1700000000099L };
        var nextState = seeded with
        {
            Matches = new Dictionary<string, Match> { ["m_x"] = m },
            Tournaments = new Dictionary<string, Tournament> { ["trn_x"] = t },
        };
        await repo.WriteAsync(nextState);

        using var conn = OpenReadOnly(repo.SqliteExportPath);
        Assert.Equal(1700000000099L, Scalar(conn, "SELECT completedAt FROM Matches WHERE id='m_x'"));
        Assert.Equal(1700000000099L, Scalar(conn, "SELECT completedAt FROM Tournaments WHERE id='trn_x'"));
    }

    [Fact]
    public async Task Sqlite_export_games_table_preserves_per_game_order_and_winner()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);
        var seeded = SeedSampleState();
        var m = seeded.Matches["m_x"] with
        {
            Games = new()
            {
                new Game(21, 19, "teamA") { Servers = new() { "p_a" } },
                new Game(18, 21, "teamB") { Servers = new() { "p_b" } },
                new Game(21, 17, "teamA") { Servers = new() { "p_a" } },
            },
        };
        await repo.WriteAsync(seeded with { Matches = new Dictionary<string, Match> { ["m_x"] = m } });

        using var conn = OpenReadOnly(repo.SqliteExportPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT gameIndex, scoreA, scoreB, winner FROM Games WHERE matchId='m_x' ORDER BY gameIndex";
        using var rdr = cmd.ExecuteReader();

        var rows = new List<(int idx, int a, int b, string winner)>();
        while (rdr.Read())
        {
            rows.Add((rdr.GetInt32(0), rdr.GetInt32(1), rdr.GetInt32(2), rdr.GetString(3)));
        }
        Assert.Equal(new[] { (0, 21, 19, "teamA"), (1, 18, 21, "teamB"), (2, 21, 17, "teamA") }, rows);
    }

    [Fact]
    public async Task Sqlite_export_indexes_are_created()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);
        await repo.WriteAsync(SeedSampleState());

        using var conn = OpenReadOnly(repo.SqliteExportPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='index' AND name NOT LIKE 'sqlite_%' ORDER BY name";
        using var rdr = cmd.ExecuteReader();
        var indexNames = new List<string>();
        while (rdr.Read()) indexNames.Add(rdr.GetString(0));
        Assert.Contains("idx_matches_tournament", indexNames);
        Assert.Contains("idx_matches_complete", indexNames);
        Assert.Contains("idx_matches_stage", indexNames);
        Assert.Contains("idx_matches_winner", indexNames);
        Assert.Contains("idx_players_countryCode", indexNames);
        Assert.Contains("idx_games_match", indexNames);
    }

    [Fact]
    public async Task Sqlite_and_JSON_master_describe_the_same_state()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);
        await repo.WriteAsync(SeedSampleState());

        // JSON: round-trip through ReadAsync. SQLite: count + spot checks.
        var jsonState = await repo.ReadAsync();

        using var conn = OpenReadOnly(repo.SqliteExportPath);
        Assert.Equal(jsonState.Players.Count,     Scalar(conn, "SELECT COUNT(*) FROM Players"));
        Assert.Equal(jsonState.Tournaments.Count, Scalar(conn, "SELECT COUNT(*) FROM Tournaments"));
        Assert.Equal(jsonState.Matches.Count,     Scalar(conn, "SELECT COUNT(*) FROM Matches"));

        // Pick the first match and confirm the SQLite row matches JSON.
        var (mid, jm) = jsonState.Matches.First();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT teamALabel, teamBLabel, gamesWonA, gamesWonB, complete, servingPlayerId FROM Matches WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", mid);
            using var rdr = cmd.ExecuteReader();
            Assert.True(rdr.Read());
            Assert.Equal(jm.TeamA?.Label, rdr.IsDBNull(0) ? null : rdr.GetString(0));
            Assert.Equal(jm.TeamB?.Label, rdr.IsDBNull(1) ? null : rdr.GetString(1));
            Assert.Equal((long)jm.GamesWonA, rdr.GetInt64(2));
            Assert.Equal((long)jm.GamesWonB, rdr.GetInt64(3));
            Assert.Equal(jm.Complete ? 1L : 0L, rdr.GetInt64(4));
            Assert.Equal(jm.ServingPlayerId, rdr.IsDBNull(5) ? null : rdr.GetString(5));
        }
    }

    [Fact]
    public async Task Concurrent_writes_serialize_through_WithLockAsync_and_export_stays_consistent()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);
        // Seed initial state.
        await repo.WriteAsync(MasterStateRepository.EmptyState());

        // Fire 20 concurrent mutations. WithLockAsync queues them on
        // its SemaphoreSlim, so each post-write export sees a consistent
        // snapshot — the final DB should reflect the last write's state.
        var tasks = Enumerable.Range(0, 20).Select(i => repo.WithLockAsync(async state =>
        {
            await Task.Yield();
            var players = new Dictionary<string, Player>(state.Players)
            {
                [$"p_{i}"] = new Player($"p_{i}", $"Player {i}", null, "", null),
            };
            return (state with { Players = players }, (object?)null);
        })).ToArray();
        await Task.WhenAll(tasks);

        using var conn = OpenReadOnly(repo.SqliteExportPath);
        Assert.Equal(20, Scalar(conn, "SELECT COUNT(*) FROM Players"));
    }

    [Fact]
    public async Task Sqlite_export_does_not_leave_stale_tmp_files_in_steady_state()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);
        await repo.WriteAsync(SeedSampleState());
        await repo.WriteAsync(SeedSampleState());
        await repo.WriteAsync(SeedSampleState());

        var leftovers = Directory.EnumerateFiles(dir, "badminton-export.db.tmp.*").ToList();
        Assert.Empty(leftovers);
    }
}
