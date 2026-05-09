namespace BadmintonTournament.Server.Persistence;

// One-shot migration of inline base64 photos to disk files.
//
// Pre-this-change, Player.Photo carried a "data:image/jpeg;base64,..."
// data URL — every API response (/api/state, /api/match/{id}, etc.)
// re-emitted hundreds of KB of image bytes per player, and every
// master-state write blew the JSON master file up to MB territory on
// modest rosters.
//
// Post-this-change, photos live on the shared drive (or the local
// cache). The Player.Photo field is kept for backwards compatibility
// with the JSON shape but is always empty in new data. This migrator
// runs once at startup, walks every player whose Photo starts with
// "data:image/", decodes the base64, writes the bytes to
// <Wasp3dPath>/<id>.<ext> (or the local cache when Wasp3dPath isn't
// writable), and clears the field.
//
// Idempotent — re-runs are no-ops because the field is already empty.
internal static class PhotoMigrator
{
    public sealed record Result(int Migrated, int Failed);

    public static async Task<Result> MigrateAsync(
        MasterStateRepository repo,
        PersistenceOptions options,
        string contentRootPath,
        CancellationToken ct = default)
    {
        var state = await repo.ReadAsync(ct);
        var dataUrlPlayers = state.Players
            .Where(kv => kv.Value.Photo is { Length: > 0 } photo && photo.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (dataUrlPlayers.Count == 0) return new Result(0, 0);

        var ext = NormaliseExtension(options.Assets.Photos.Extension);
        var primaryDir = options.Assets.Photos.Wasp3dPath;
        var fallbackDir = options.ResolvePhotosLocalCacheDir(contentRootPath);

        int migrated = 0;
        int failed = 0;
        var clearedIds = new HashSet<string>();

        foreach (var (id, p) in dataUrlPlayers)
        {
            byte[]? bytes = TryDecodeDataUrl(p.Photo);
            if (bytes is null)
            {
                failed++;
                continue;
            }
            var filename = $"{id}{ext}";
            if (TryWriteAtomic(primaryDir, filename, bytes) || TryWriteAtomic(fallbackDir, filename, bytes))
            {
                migrated++;
                clearedIds.Add(id);
            }
            else
            {
                failed++;
            }
        }

        if (clearedIds.Count > 0)
        {
            await repo.WithLockAsync<object?>(async s =>
            {
                await Task.CompletedTask;
                var players = new Dictionary<string, Player>(s.Players);
                foreach (var id in clearedIds)
                {
                    if (players.TryGetValue(id, out var p))
                    {
                        players[id] = p with { Photo = "" };
                    }
                }
                return (s with { Players = players }, (object?)null);
            }, ct);
        }

        if (migrated > 0 || failed > 0)
        {
            Console.Error.WriteLine($"[PhotoMigrator] migrated {migrated} inline photo(s) to disk; failed {failed}.");
        }

        return new Result(migrated, failed);
    }

    // Strip the "data:image/<type>;base64," prefix (case insensitive) and
    // decode. Returns null on malformed input rather than throwing — the
    // migrator counts those as failures and leaves the inline photo in
    // place so the operator can inspect.
    private static byte[]? TryDecodeDataUrl(string dataUrl)
    {
        if (string.IsNullOrEmpty(dataUrl)) return null;
        var commaIdx = dataUrl.IndexOf(',');
        if (commaIdx < 0) return null;
        var prefix = dataUrl.Substring(0, commaIdx);
        if (!prefix.Contains(";base64", StringComparison.OrdinalIgnoreCase)) return null;
        var b64 = dataUrl.Substring(commaIdx + 1);
        try
        {
            return Convert.FromBase64String(b64);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static bool TryWriteAtomic(string? dir, string filename, byte[] bytes)
    {
        if (string.IsNullOrEmpty(dir)) return false;
        try
        {
            Directory.CreateDirectory(dir);
            var finalPath = Path.Combine(dir, filename);
            var tmpPath = $"{finalPath}.tmp.{Environment.ProcessId}.{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
            File.WriteAllBytes(tmpPath, bytes);
            File.Move(tmpPath, finalPath, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string NormaliseExtension(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return ".jpg";
        var trimmed = raw.TrimStart('.');
        return "." + trimmed.ToLowerInvariant();
    }
}
