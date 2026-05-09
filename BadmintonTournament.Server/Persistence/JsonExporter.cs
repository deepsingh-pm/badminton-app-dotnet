using System.Text.Json;

namespace BadmintonTournament.Server.Persistence;

// Writes a derived JSON view of the master state. SQLite is the source of
// truth in v2; this file is the mirror that ODBC/Wasp scenes, ad-hoc tooling,
// and the v1-style "open the JSON file in a text editor" workflow continue
// to bind to.
//
// Same atomic-write pattern the v1 master used: serialize to a tmp file in
// the same directory, then File.Move(..., overwrite: true) on top of the
// live file. A partial write can never produce a half-populated JSON
// visible to readers.
//
// Best-effort semantics — if the export throws, the SQLite write has
// already committed, so the next successful export rebuilds the file from
// scratch and closes the gap. The caller logs and continues.
internal static class JsonExporter
{
    public static async Task ExportAsync(MasterState state, string filePath, JsonSerializerOptions jsonOptions, CancellationToken ct = default)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var text = JsonSerializer.Serialize(state, jsonOptions);
        await AtomicWriteAsync(filePath, text, ct);
    }

    private static async Task AtomicWriteAsync(string filePath, string data, CancellationToken ct)
    {
        var tmp = $"{filePath}.tmp.{Environment.ProcessId}.{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
        await File.WriteAllTextAsync(tmp, data, ct);
        // File.Move with overwrite=true is atomic on Windows (MoveFileEx +
        // REPLACE_EXISTING) and atomic on POSIX (rename(2)).
        File.Move(tmp, filePath, overwrite: true);
    }
}
