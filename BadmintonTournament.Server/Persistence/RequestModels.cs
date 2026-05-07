using System.Text.RegularExpressions;

namespace BadmintonTournament.Server.Persistence;

// Permissive PUT /api/player body. Photo and CreatedAt may be omitted; the
// endpoint backfills sensible defaults and merges over the existing record.
public sealed record PlayerInput
{
    public string? Id { get; init; }
    public required string Name { get; init; }
    public Country? Country { get; init; }
    public string? Photo { get; init; }
    public string? CreatedAt { get; init; }
}

internal static class IdValidation
{
    // Mirrors safeId() in server.js: ^[a-zA-Z0-9_-]+$ AND length 1..64.
    private static readonly Regex Pattern = new("^[a-zA-Z0-9_-]+$", RegexOptions.Compiled);

    public static bool IsValid(string? id)
        => !string.IsNullOrEmpty(id) && id!.Length <= 64 && Pattern.IsMatch(id);
}
