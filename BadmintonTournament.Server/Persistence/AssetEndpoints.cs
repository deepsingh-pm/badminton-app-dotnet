using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace BadmintonTournament.Server.Persistence;

// Asset-file proxy. Every photo and flag the operator UI displays is a
// real file on disk — same files Wasp3D scenes bind to via flagPath /
// photoPath, single source of truth. The web UI doesn't go to the disk
// directly (browsers can't open file:// from an HTTP origin); it goes
// through these endpoints, which template the same path the wasp views
// hand to graphics scenes.
//
// Read fallback: every GET tries the configured Wasp3dPath first, then
// the local cache directory under OutputDirectory. The fallback exists
// for two cases:
//   * the shared drive isn't mapped on this machine (dev box, demo
//     laptop) — files migrated from inline base64 land in the cache
//     instead, and reads continue to work;
//   * the operator hasn't dropped the file on the shared drive yet but
//     uploaded one through the web UI — the upload writes to wherever
//     it can, the read finds it.
//
// Write (upload) path: same fallback. Try Wasp3dPath; on IO failure,
// fall back to the local cache. The upload endpoint always reports
// success on either; the operator-visible result is "the photo shows
// up next time you reload".
//
// Security: filename is path-traversal-checked against a small allowed
// extension set, '..' / directory separators / absolute-path prefixes
// are all rejected before any filesystem call.
public static class AssetEndpoints
{
    // Cap on uploaded photo bytes. Plenty for a 256x256 JPEG; defends
    // against trivial DoS by upload.
    private const long MaxUploadBytes = 5 * 1024 * 1024;

    private static readonly Dictionary<string, string> ImageContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"]  = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"]  = "image/png",
        [".webp"] = "image/webp",
        [".gif"]  = "image/gif",
        [".svg"]  = "image/svg+xml",
        [".bmp"]  = "image/bmp",
    };

    public static IEndpointRouteBuilder MapAssetEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/asset/photo/{filename}", GetPhoto)
           .WithName("GetAssetPhoto")
           .WithTags("Assets")
           .WithSummary("Read a player photo from the shared drive.")
           .WithDescription("Resolves <Persistence.Assets.Photos.Wasp3dPath>/{filename} on the server's local filesystem (which can be a mapped network drive). Falls back to the local cache directory (<OutputDirectory>/<Persistence.Assets.Photos.LocalCachePath>) when the primary path doesn't have the file. 404 when neither location has it. Filenames are sanitised — directory separators and '..' segments are rejected.");

        app.MapGet("/api/asset/flag/{filename}", GetFlag)
           .WithName("GetAssetFlag")
           .WithTags("Assets")
           .WithSummary("Read a country flag from the shared drive.")
           .WithDescription("Same shape as /api/asset/photo/{filename} but rooted at <Persistence.Assets.Flags.Wasp3dPath> with the flags' local-cache fallback. Used by the web UI's <Flag> component.");

        app.MapPost("/api/asset/photo/{playerId}", PostPhoto)
           .WithName("PostAssetPhoto")
           .WithTags("Assets")
           .WithSummary("Upload a player photo to the shared drive.")
           .WithDescription("Writes the request body bytes to <Persistence.Assets.Photos.Wasp3dPath>/{playerId}.{Extension}. Falls back to the local cache directory when Wasp3dPath isn't writable. Body is the raw image bytes; Content-Type is detected from the extension chosen by the configured Photos.Extension setting (default .jpg). 5 MB upload cap.")
           .Accepts<byte[]>("application/octet-stream", "image/jpeg", "image/png", "image/webp")
           .Produces<OkResponse>(StatusCodes.Status200OK)
           .Produces<ErrorResponse>(StatusCodes.Status400BadRequest)
           .DisableAntiforgery();

        return app;
    }

    // ---------------- handlers ----------------

    private static IResult GetPhoto(string filename, IOptions<PersistenceOptions> opts, IHostEnvironment env)
    {
        var sanitized = SanitizeFilename(filename);
        if (sanitized is null) return InvalidFilename();

        var primary = ResolveOnPath(opts.Value.Assets.Photos.Wasp3dPath, sanitized);
        var fallback = ResolveOnPath(opts.Value.ResolvePhotosLocalCacheDir(env.ContentRootPath), sanitized);
        return ServeFirstMatch(primary, fallback);
    }

    private static IResult GetFlag(string filename, IOptions<PersistenceOptions> opts, IHostEnvironment env)
    {
        var sanitized = SanitizeFilename(filename);
        if (sanitized is null) return InvalidFilename();

        var primary = ResolveOnPath(opts.Value.Assets.Flags.Wasp3dPath, sanitized);
        var fallback = ResolveOnPath(opts.Value.ResolveFlagsLocalCacheDir(env.ContentRootPath), sanitized);
        return ServeFirstMatch(primary, fallback);
    }

    private static async Task<IResult> PostPhoto(string playerId, HttpRequest request, IOptions<PersistenceOptions> opts, IHostEnvironment env, CancellationToken ct)
    {
        // Re-use IdValidation — playerId follows the same shape as every
        // other id in the system (alphanumeric + underscore + hyphen).
        if (!IdValidation.IsValid(playerId)) return Results.Json(new ErrorResponse { Error = "Invalid id" }, statusCode: StatusCodes.Status400BadRequest);

        var photoCfg = opts.Value.Assets.Photos;
        var ext = NormaliseExtension(photoCfg.Extension);
        var filename = $"{playerId}{ext}";

        // Read body with a hard size cap — defends against a 4 GB upload
        // exhausting the disk before we notice.
        await using var ms = new MemoryStream();
        var buf = new byte[8192];
        long total = 0;
        var body = request.Body;
        while (true)
        {
            var n = await body.ReadAsync(buf.AsMemory(0, buf.Length), ct);
            if (n == 0) break;
            total += n;
            if (total > MaxUploadBytes)
            {
                return Results.Json(new ErrorResponse { Error = "payload_too_large" }, statusCode: StatusCodes.Status413PayloadTooLarge);
            }
            ms.Write(buf, 0, n);
        }
        if (total == 0)
        {
            return Results.Json(new ErrorResponse { Error = "empty_body" }, statusCode: StatusCodes.Status400BadRequest);
        }

        var bytes = ms.ToArray();

        // Try Wasp3dPath first; on IO failure (drive not mapped, ACLs)
        // fall back to the local cache. Either outcome lets the upload
        // succeed from the operator's perspective.
        var primaryDir = photoCfg.Wasp3dPath;
        var fallbackDir = opts.Value.ResolvePhotosLocalCacheDir(env.ContentRootPath);

        if (TryWriteAtomic(primaryDir, filename, bytes)) return Results.Json(new OkResponse { Ok = true });
        if (TryWriteAtomic(fallbackDir, filename, bytes)) return Results.Json(new OkResponse { Ok = true });

        return Results.Json(new ErrorResponse { Error = "write_failed" }, statusCode: StatusCodes.Status500InternalServerError);
    }

    // ---------------- helpers ----------------

    // Returns the sanitized basename or null when the input is unsafe.
    // Allows letters, digits, period, underscore, hyphen, plus space and
    // unicode letters (so "Türkiye.png" passes). Rejects: empty,
    // directory separators, leading dot/dot-dot, absolute drive prefixes,
    // and any extension outside the image whitelist.
    internal static string? SanitizeFilename(string? input)
    {
        if (string.IsNullOrEmpty(input)) return null;
        if (input.Length > 200) return null;
        if (input.Contains('/') || input.Contains('\\')) return null;
        if (input.Contains("..")) return null;
        // Reject Windows drive prefixes ("C:") and any null bytes.
        if (input.Contains(':') || input.Contains('\0')) return null;
        // Reject any leading dot — disallows the various dotfile / hidden
        // edge cases without enumerating them.
        if (input.StartsWith(".")) return null;

        var ext = Path.GetExtension(input);
        if (string.IsNullOrEmpty(ext)) return null;
        if (!ImageContentTypes.ContainsKey(ext)) return null;

        return input;
    }

    // Resolves <root>/<filename> only when both root is non-empty and the
    // resulting path actually exists. Returns null otherwise so the
    // caller's null-coalescing fallback works.
    private static string? ResolveOnPath(string? root, string filename)
    {
        if (string.IsNullOrEmpty(root)) return null;
        try
        {
            var full = Path.Combine(root, filename);
            return File.Exists(full) ? full : null;
        }
        catch
        {
            // Path.Combine can throw on malformed roots — treat as "not
            // resolvable" so the fallback chain continues.
            return null;
        }
    }

    private static IResult ServeFirstMatch(string? primary, string? fallback)
    {
        var hit = primary ?? fallback;
        if (hit is null) return Results.NotFound(new ErrorResponse { Error = "not_found" });

        var contentType = ImageContentTypes.TryGetValue(Path.GetExtension(hit), out var ct)
            ? ct
            : "application/octet-stream";

        // PhysicalFile streams the file with proper byte-range support
        // and ETag handling — important so browsers cache flag and photo
        // textures across page loads.
        return Results.File(hit, contentType, enableRangeProcessing: true);
    }

    private static bool TryWriteAtomic(string dir, string filename, byte[] bytes)
    {
        if (string.IsNullOrEmpty(dir)) return false;
        try
        {
            Directory.CreateDirectory(dir);
            var finalPath = Path.Combine(dir, filename);
            var tmpPath = $"{finalPath}.tmp.{Environment.ProcessId}.{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
            File.WriteAllBytes(tmpPath, bytes);
            // File.Move with overwrite=true is atomic on Windows
            // (MoveFileEx + REPLACE_EXISTING) and atomic on POSIX
            // (rename(2)) — same pattern the JSON exporter uses.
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

    private static IResult InvalidFilename()
        => Results.Json(new ErrorResponse { Error = "invalid_filename" }, statusCode: StatusCodes.Status400BadRequest);
}
