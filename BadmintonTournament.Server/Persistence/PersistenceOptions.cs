namespace BadmintonTournament.Server.Persistence;

// Mirrors the Node config.json shape so a future shared-config story is easy.
// Section name in appsettings.json: "Persistence".
public sealed class PersistenceOptions
{
    public const string SectionName = "Persistence";

    public string OutputDirectory { get; set; } = "./scoring-output";
    public string MasterFilename { get; set; } = "badminton.json";
    public bool PrettyPrint { get; set; } = true;

    // Best-effort SQLite export of the master state. Regenerated on every
    // successful JSON write. JSON is the source of truth; the SQLite file
    // is a derived, read-only analytical view (Wasp3D ODBC scenes, ad-hoc
    // SQL queries). A failed export is logged but does not fail the JSON
    // write — set EnableSqliteExport = false to skip it entirely.
    public bool EnableSqliteExport { get; set; } = true;
    public string SqliteExportFilename { get; set; } = "badminton-export.db";

    public AssetsOptions Assets { get; set; } = new();

    public string ResolveOutputDirectory(string contentRoot)
    {
        if (Path.IsPathRooted(OutputDirectory)) return OutputDirectory;
        if (OutputDirectory.StartsWith(@"\\") || OutputDirectory.StartsWith("//")) return OutputDirectory;
        return Path.GetFullPath(Path.Combine(contentRoot, OutputDirectory));
    }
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
}

public sealed class PhotosOptions
{
    // Same Wasp3dPath casing trick as FlagsOptions.
    // FilenameKey defaults to "id" (player IDs are unique across the roster);
    // "name" works for casual setups but breaks if two players share a name.
    public string Wasp3dPath { get; set; } = @"X:\Wasp3D\Textures\Players";
    public string FilenameKey { get; set; } = "id";
    public string Extension { get; set; } = "jpg";
}
