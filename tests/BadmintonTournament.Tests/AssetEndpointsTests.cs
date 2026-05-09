using System.Net;
using System.Net.Http.Headers;
using System.Text;
using BadmintonTournament.Server.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace BadmintonTournament.Tests;

// Integration tests for /api/asset/photo/{filename} +
// /api/asset/flag/{filename} + POST /api/asset/photo/{playerId}.
// Uses the standard WebApplicationFactory<Program> harness, with
// per-test temp directories that double as both OutputDirectory and
// the asset Wasp3dPath / LocalCachePath roots — keeps the filesystem
// state self-contained and lets us assert the file landed exactly
// where the resolution rule said it would.
public sealed class AssetEndpointsTests : IClassFixture<AssetEndpointsTests.PerClassFactory>
{
    private readonly PerClassFactory _factory;
    private readonly HttpClient _client;

    public AssetEndpointsTests(PerClassFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    // ---------- GET ----------

    [Fact]
    public async Task GET_photo_returns_404_when_filename_not_present_anywhere()
    {
        var res = await _client.GetAsync("/api/asset/photo/missing-player.jpg");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task GET_photo_serves_from_wasp3d_path_when_present()
    {
        var bytes = MakeJpeg();
        var primaryPath = Path.Combine(_factory.PhotosPrimaryDir, "p_primary.jpg");
        File.WriteAllBytes(primaryPath, bytes);

        var res = await _client.GetAsync("/api/asset/photo/p_primary.jpg");
        res.EnsureSuccessStatusCode();
        Assert.Equal("image/jpeg", res.Content.Headers.ContentType?.MediaType);
        var body = await res.Content.ReadAsByteArrayAsync();
        Assert.Equal(bytes, body);
    }

    [Fact]
    public async Task GET_photo_falls_back_to_local_cache_when_wasp3d_path_missing()
    {
        var bytes = MakeJpeg();
        // Nothing in primary; place file in the local cache.
        var cachePath = Path.Combine(_factory.PhotosCacheDir, "p_cache.jpg");
        Directory.CreateDirectory(_factory.PhotosCacheDir);
        File.WriteAllBytes(cachePath, bytes);

        var res = await _client.GetAsync("/api/asset/photo/p_cache.jpg");
        res.EnsureSuccessStatusCode();
        var body = await res.Content.ReadAsByteArrayAsync();
        Assert.Equal(bytes, body);
    }

    [Fact]
    public async Task GET_flag_serves_from_wasp3d_path_with_correct_content_type()
    {
        // PNGs get image/png even though the extension key is the same
        // length as jpg — pin the extension-driven content-type table.
        var bytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0 };
        var path = Path.Combine(_factory.FlagsPrimaryDir, "India.png");
        File.WriteAllBytes(path, bytes);

        var res = await _client.GetAsync("/api/asset/flag/India.png");
        res.EnsureSuccessStatusCode();
        Assert.Equal("image/png", res.Content.Headers.ContentType?.MediaType);
    }

    // ---------- path-traversal guards ----------

    [Theory]
    [InlineData("..%2Fescape.jpg")]
    [InlineData("..%5Cescape.jpg")]
    [InlineData("subdir%2Fnested.jpg")]
    [InlineData("noextension")]
    [InlineData("evil.exe")]
    public async Task GET_photo_rejects_unsafe_filenames(string raw)
    {
        // The route literally contains the segment so we have to compose
        // an URL that survives ASP.NET's route matching but still hits
        // the sanitiser.
        var res = await _client.GetAsync($"/api/asset/photo/{raw}");
        Assert.NotEqual(HttpStatusCode.OK, res.StatusCode);
    }

    // ---------- POST ----------

    [Fact]
    public async Task POST_photo_writes_file_to_wasp3d_path_and_returns_ok()
    {
        var bytes = MakeJpeg();
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");

        var res = await _client.PostAsync("/api/asset/photo/p_upload1", content);
        res.EnsureSuccessStatusCode();
        var bodyText = await res.Content.ReadAsStringAsync();
        Assert.Contains("\"ok\":true", bodyText);

        var landed = Path.Combine(_factory.PhotosPrimaryDir, "p_upload1.jpg");
        Assert.True(File.Exists(landed), $"missing: {landed}");
        Assert.Equal(bytes, await File.ReadAllBytesAsync(landed));
    }

    [Fact]
    public async Task POST_photo_then_GET_round_trips_the_bytes()
    {
        var bytes = MakeJpeg(seed: 42);
        var post = await _client.PostAsync(
            "/api/asset/photo/p_roundtrip",
            new ByteArrayContent(bytes) { Headers = { ContentType = new("image/jpeg") } });
        post.EnsureSuccessStatusCode();

        var get = await _client.GetAsync("/api/asset/photo/p_roundtrip.jpg");
        get.EnsureSuccessStatusCode();
        var roundTripped = await get.Content.ReadAsByteArrayAsync();
        Assert.Equal(bytes, roundTripped);
    }

    [Fact]
    public async Task POST_photo_with_invalid_id_returns_400()
    {
        var res = await _client.PostAsync(
            "/api/asset/photo/has space",
            new ByteArrayContent(new byte[] { 0xFF, 0xD8 }));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task POST_photo_with_empty_body_returns_400()
    {
        var res = await _client.PostAsync("/api/asset/photo/p_empty", new ByteArrayContent(Array.Empty<byte>()));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    // ---------- helpers ----------

    private static byte[] MakeJpeg(byte seed = 1)
    {
        // Minimal JPEG-ish bytes (FF D8 .. FF D9). Server doesn't parse;
        // the test only cares about round-trip equality + content-type.
        var bytes = new byte[256];
        bytes[0] = 0xFF;
        bytes[1] = 0xD8;
        for (int i = 2; i < bytes.Length - 2; i++) bytes[i] = (byte)(seed + i);
        bytes[^2] = 0xFF;
        bytes[^1] = 0xD9;
        return bytes;
    }

    public sealed class PerClassFactory : WebApplicationFactory<Program>
    {
        public string TempDir { get; } = Path.Combine(Path.GetTempPath(), "BadmintonTournament.AssetTests", Guid.NewGuid().ToString("N"));
        public string PhotosPrimaryDir => Path.Combine(TempDir, "wasp-photos");
        public string PhotosCacheDir => Path.Combine(TempDir, "scoring-output", "photos-cache");
        public string FlagsPrimaryDir => Path.Combine(TempDir, "wasp-flags");
        public string FlagsCacheDir => Path.Combine(TempDir, "scoring-output", "flags-cache");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            Directory.CreateDirectory(TempDir);
            Directory.CreateDirectory(PhotosPrimaryDir);
            Directory.CreateDirectory(FlagsPrimaryDir);
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, cfg) =>
            {
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Persistence:OutputDirectory"] = Path.Combine(TempDir, "scoring-output"),
                    ["Persistence:MasterFilename"] = "badminton.json",
                    ["Persistence:Assets:Photos:Wasp3dPath"] = PhotosPrimaryDir,
                    ["Persistence:Assets:Photos:LocalCachePath"] = "photos-cache",
                    ["Persistence:Assets:Photos:FilenameKey"] = "id",
                    ["Persistence:Assets:Photos:Extension"] = "jpg",
                    ["Persistence:Assets:Flags:Wasp3dPath"] = FlagsPrimaryDir,
                    ["Persistence:Assets:Flags:LocalCachePath"] = "flags-cache",
                    ["Persistence:Assets:Flags:FilenameKey"] = "name",
                    ["Persistence:Assets:Flags:Extension"] = "png",
                });
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            try { if (Directory.Exists(TempDir)) Directory.Delete(TempDir, recursive: true); } catch { }
        }
    }
}
