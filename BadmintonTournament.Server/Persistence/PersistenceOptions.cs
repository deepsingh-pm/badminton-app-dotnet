namespace BadmintonTournament.Server.Persistence;

// Section name in appsettings.json: "Persistence".
//
// v2 layout:
//
//   Persistence
//     OutputDirectory      — base dir for the SQLite DB and JSON export
//     MasterFilename       — kept for /api/config compatibility and v1 import
//                            detection (look for this filename when no DB
//                            exists yet)
//     PrettyPrint          — JSON export indentation
//     EnableJsonExport     — derived JSON view written after every SQL save
//     JsonExportFilename   — name of the JSON export file
//     Database
//       ConnectionString   — explicit override; default is computed from
//                            OutputDirectory + DatabaseFilename
//       DatabaseFilename
//     Assets
//       Flags / Photos     — Wasp3D texture paths (unchanged in v2)
public sealed class PersistenceOptions
{
    public const string SectionName = "Persistence";

    public string OutputDirectory { get; set; } = "./scoring-output";
    public string MasterFilename { get; set; } = "badminton.json";
    public bool PrettyPrint { get; set; } = true;

    // Best-effort JSON view of the master state. Regenerated on every
    // successful SQL save. SQLite is the source of truth in v2; the JSON
    // file is a derived export so legacy tooling (Wasp3D ODBC scenes that
    // pre-date the SQL exporter, ad-hoc inspection) keeps working. A failed
    // export is logged but does not fail the SQL write — set
    // EnableJsonExport = false to skip it entirely.
    public bool EnableJsonExport { get; set; } = true;
    public string JsonExportFilename { get; set; } = "badminton-export.json";

    public DatabaseOptions Database { get; set; } = new();

    public AssetsOptions Assets { get; set; } = new();

    public string ResolveOutputDirectory(string contentRoot)
    {
        if (Path.IsPathRooted(OutputDirectory)) return OutputDirectory;
        if (OutputDirectory.StartsWith(@"\\") || OutputDirectory.StartsWith("//")) return OutputDirectory;
        return Path.GetFullPath(Path.Combine(contentRoot, OutputDirectory));
    }

    public string ResolveDatabasePath(string contentRoot)
    {
        var dir = ResolveOutputDirectory(contentRoot);
        return Path.Combine(dir, Database.DatabaseFilename);
    }

    public string ResolveConnectionString(string contentRoot)
    {
        if (!string.IsNullOrEmpty(Database.ConnectionString)) return Database.ConnectionString!;
        return $"Data Source={ResolveDatabasePath(contentRoot)}";
    }

    public string ResolvePhotosLocalCacheDir(string contentRoot)
        => ResolveAssetCacheDir(Assets.Photos.LocalCachePath, contentRoot);

    public string ResolveFlagsLocalCacheDir(string contentRoot)
        => ResolveAssetCacheDir(Assets.Flags.LocalCachePath, contentRoot);

    // Asset local-cache paths resolve relative to OutputDirectory (so the
    // default "photos" lives at "<output>/photos"). Absolute paths and
    // UNC paths pass through.
    private string ResolveAssetCacheDir(string raw, string contentRoot)
    {
        if (string.IsNullOrEmpty(raw)) return Path.Combine(ResolveOutputDirectory(contentRoot), "");
        if (Path.IsPathRooted(raw)) return raw;
        if (raw.StartsWith(@"\\") || raw.StartsWith("//")) return raw;
        return Path.GetFullPath(Path.Combine(ResolveOutputDirectory(contentRoot), raw));
    }
}

public sealed class DatabaseOptions
{
    // Optional — when set, overrides the computed default. Leave null/empty
    // in production; the default puts the DB next to the JSON export under
    // OutputDirectory, which is exactly where v1 deployments expected
    // scoring data to live.
    public string? ConnectionString { get; set; }

    public string DatabaseFilename { get; set; } = "badminton.db";
}

public sealed class AssetsOptions
{
    public FlagsOptions Flags { get; set; } = new();
    public PhotosOptions Photos { get; set; } = new();
}

public sealed class FlagsOptions
{
    // Property name is "Wasp3dPath" (lowercase d) so JsonNamingPolicy.CamelCase
    // produces the wire format "wasp3dPath" — Node config.json uses that exact
    // casing, and the parity contract preserves it.
    public string Wasp3dPath { get; set; } = @"X:\Wasp3D\Textures\Flags";
    public string FilenameKey { get; set; } = "name";
    public string Extension { get; set; } = "png";

    // Local fallback used by /api/asset/flag/{name} when the configured
    // Wasp3dPath isn't reachable (e.g. shared drive not mapped on this
    // machine). Resolved relative to OutputDirectory at startup. Reads
    // try Wasp3dPath first then this path; writes try Wasp3dPath first
    // and fall back here when Wasp3dPath is not writable.
    public string LocalCachePath { get; set; } = "flags";
}

public sealed class PhotosOptions
{
    // Same Wasp3dPath casing trick as FlagsOptions.
    // FilenameKey defaults to "id" (player IDs are unique across the roster);
    // "name" works for casual setups but breaks if two players share a name.
    public string Wasp3dPath { get; set; } = @"X:\Wasp3D\Textures\Players";
    public string FilenameKey { get; set; } = "id";
    public string Extension { get; set; } = "jpg";

    // Same fallback story as FlagsOptions.LocalCachePath. The startup
    // photo migration (data-URL -> file) writes here when Wasp3dPath
    // can't accept writes; the asset GET endpoint reads from here when
    // Wasp3dPath doesn't have the file.
    public string LocalCachePath { get; set; } = "photos";
}
