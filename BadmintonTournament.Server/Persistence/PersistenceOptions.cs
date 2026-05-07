namespace BadmintonTournament.Server.Persistence;

// Mirrors the Node config.json shape so a future shared-config story is easy.
// Section name in appsettings.json: "Persistence".
public sealed class PersistenceOptions
{
    public const string SectionName = "Persistence";

    public string OutputDirectory { get; set; } = "./scoring-output";
    public string MasterFilename { get; set; } = "badminton.json";
    public bool PrettyPrint { get; set; } = true;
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
