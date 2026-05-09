using BadmintonTournament.Server.Persistence;

namespace BadmintonTournament.Tests;

// Pure-function tests for the inline-photo migrator. Drives
// MasterStateRepository directly (no HTTP harness) so we can seed a
// fixture with data: URLs and assert the migrator wrote the bytes
// and cleared the inline field. The matching JSON-size shrink
// assertion runs against the JSON exporter — pinning that the master
// file actually gets small after migration.
public sealed class PhotoMigratorTests
{
    private static string MakeTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "BadmintonTournament.PhotoMigratorTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static MasterStateRepository BuildRepo(string outputDir, PhotosOptions photos, FlagsOptions? flags = null)
    {
        var options = new PersistenceOptions
        {
            OutputDirectory = outputDir,
            MasterFilename = "badminton.json",
            EnableJsonExport = true,
            JsonExportFilename = "badminton-export.json",
            Assets = new AssetsOptions
            {
                Photos = photos,
                Flags = flags ?? new FlagsOptions(),
            },
        };
        return new MasterStateRepository(options, contentRootPath: outputDir, nowMs: () => 1778100000000L);
    }

    // Synthesise a player whose Photo is a base64 data URL — every
    // pre-migration deployment had inline photos shaped exactly this
    // way (compressed JPEG in a data: URL).
    private static Player PlayerWithInlinePhoto(string id, string name, byte[] bytes)
    {
        var b64 = Convert.ToBase64String(bytes);
        return new Player(id, name, new Country("IN", "India"), $"data:image/jpeg;base64,{b64}", "2026-01-01T00:00:00.000Z");
    }

    [Fact]
    public async Task Migrates_a_data_url_photo_into_the_wasp3d_path_and_clears_the_field()
    {
        var dir = MakeTempDir();
        var primary = Path.Combine(dir, "wasp-photos");
        Directory.CreateDirectory(primary);
        var photos = new PhotosOptions { Wasp3dPath = primary, FilenameKey = "id", Extension = "jpg", LocalCachePath = "photos-cache" };
        var repo = BuildRepo(dir, photos);

        var bytes = MakeJpeg(seed: 7);
        var seeded = MasterStateRepository.EmptyState() with
        {
            Players = new Dictionary<string, Player>
            {
                ["p_alpha"] = PlayerWithInlinePhoto("p_alpha", "Alpha", bytes),
            }
        };
        await repo.WriteAsync(seeded);

        var options = new PersistenceOptions
        {
            OutputDirectory = dir,
            Assets = new AssetsOptions { Photos = photos, Flags = new FlagsOptions() },
        };
        var result = await PhotoMigrator.MigrateAsync(repo, options, dir);

        Assert.Equal(1, result.Migrated);
        Assert.Equal(0, result.Failed);

        var landed = Path.Combine(primary, "p_alpha.jpg");
        Assert.True(File.Exists(landed), $"missing: {landed}");
        Assert.Equal(bytes, await File.ReadAllBytesAsync(landed));

        var state = await repo.ReadAsync();
        Assert.Equal("", state.Players["p_alpha"].Photo);
    }

    [Fact]
    public async Task Falls_back_to_local_cache_when_wasp3d_path_is_not_writable()
    {
        var dir = MakeTempDir();
        // Point Wasp3dPath at a path inside a read-only file (not a
        // directory). The migrator's TryWriteAtomic catches the IO
        // exception and falls through to the local cache.
        var blockingFile = Path.Combine(dir, "blocking-file");
        await File.WriteAllTextAsync(blockingFile, "");
        var primary = Path.Combine(blockingFile, "subdir-cant-create-here");
        var photos = new PhotosOptions { Wasp3dPath = primary, FilenameKey = "id", Extension = "jpg", LocalCachePath = "photos-cache" };
        var repo = BuildRepo(dir, photos);

        var bytes = MakeJpeg(seed: 13);
        var seeded = MasterStateRepository.EmptyState() with
        {
            Players = new Dictionary<string, Player>
            {
                ["p_beta"] = PlayerWithInlinePhoto("p_beta", "Beta", bytes),
            }
        };
        await repo.WriteAsync(seeded);

        var options = new PersistenceOptions
        {
            OutputDirectory = dir,
            Assets = new AssetsOptions { Photos = photos, Flags = new FlagsOptions() },
        };
        var result = await PhotoMigrator.MigrateAsync(repo, options, dir);

        Assert.Equal(1, result.Migrated);

        var fallback = Path.Combine(dir, "photos-cache", "p_beta.jpg");
        Assert.True(File.Exists(fallback), $"expected fallback at {fallback}");
        Assert.Equal(bytes, await File.ReadAllBytesAsync(fallback));

        var state = await repo.ReadAsync();
        Assert.Equal("", state.Players["p_beta"].Photo);
    }

    [Fact]
    public async Task Is_idempotent_on_already_migrated_state()
    {
        // Re-running the migrator against state where every player has
        // photo: "" should be a no-op — Migrated and Failed both 0.
        var dir = MakeTempDir();
        var primary = Path.Combine(dir, "wasp-photos");
        Directory.CreateDirectory(primary);
        var photos = new PhotosOptions { Wasp3dPath = primary, FilenameKey = "id", Extension = "jpg", LocalCachePath = "photos-cache" };
        var repo = BuildRepo(dir, photos);

        await repo.WriteAsync(MasterStateRepository.EmptyState() with
        {
            Players = new Dictionary<string, Player>
            {
                ["p_clean"] = new Player("p_clean", "Clean", null, "", null),
            }
        });

        var options = new PersistenceOptions
        {
            OutputDirectory = dir,
            Assets = new AssetsOptions { Photos = photos, Flags = new FlagsOptions() },
        };
        var result = await PhotoMigrator.MigrateAsync(repo, options, dir);

        Assert.Equal(0, result.Migrated);
        Assert.Equal(0, result.Failed);
    }

    [Fact]
    public async Task Master_state_size_drops_dramatically_after_migration()
    {
        // Pin the headline win: the JSON export was bloated by inline
        // base64 bytes pre-migration; after migration the same fixture
        // is small enough to fit comfortably under 5 KB.
        var dir = MakeTempDir();
        var primary = Path.Combine(dir, "wasp-photos");
        Directory.CreateDirectory(primary);
        var photos = new PhotosOptions { Wasp3dPath = primary, FilenameKey = "id", Extension = "jpg", LocalCachePath = "photos-cache" };
        var repo = BuildRepo(dir, photos);

        // Each fixture player carries a ~50 KB chunk of inline base64
        // — four players totals ~200 KB before migration, well above
        // the 5 KB target.
        var seeded = MasterStateRepository.EmptyState() with
        {
            Players = new Dictionary<string, Player>
            {
                ["p_a"] = PlayerWithInlinePhoto("p_a", "Alpha", MakeJpeg(size: 50_000, seed: 1)),
                ["p_b"] = PlayerWithInlinePhoto("p_b", "Bravo", MakeJpeg(size: 50_000, seed: 2)),
                ["p_c"] = PlayerWithInlinePhoto("p_c", "Charlie", MakeJpeg(size: 50_000, seed: 3)),
                ["p_d"] = PlayerWithInlinePhoto("p_d", "Delta", MakeJpeg(size: 50_000, seed: 4)),
            }
        };
        await repo.WriteAsync(seeded);

        var jsonPath = repo.JsonExportPath;
        Assert.True(File.Exists(jsonPath), "JSON export should exist after first write");
        var preLen = new FileInfo(jsonPath).Length;
        Assert.True(preLen > 100_000, $"pre-migration JSON should be large; got {preLen} bytes");

        var options = new PersistenceOptions
        {
            OutputDirectory = dir,
            Assets = new AssetsOptions { Photos = photos, Flags = new FlagsOptions() },
            EnableJsonExport = true,
            JsonExportFilename = "badminton-export.json",
        };
        var result = await PhotoMigrator.MigrateAsync(repo, options, dir);
        Assert.Equal(4, result.Migrated);

        var postLen = new FileInfo(jsonPath).Length;
        Assert.True(postLen < 5_000, $"post-migration JSON should be < 5 KB; got {postLen} bytes");
    }

    private static byte[] MakeJpeg(int size = 256, byte seed = 1)
    {
        var bytes = new byte[size];
        bytes[0] = 0xFF;
        bytes[1] = 0xD8;
        for (int i = 2; i < bytes.Length - 2; i++) bytes[i] = (byte)(seed + i);
        bytes[^2] = 0xFF;
        bytes[^1] = 0xD9;
        return bytes;
    }
}
