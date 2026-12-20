using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WindowsSourceSwitcher.Tray;
using Xunit;

namespace WindowsSourceSwitcher.Tray.Tests;

public sealed class GitHubUpdateTests
{
    [Fact]
    public async Task AutomaticChecksAvoidCredentialLookupOnPublicReleases()
    {
        using var client = new HttpClient(new PublicReleaseHandler());
        var feed = new GitHubUpdateFeed(client, _ => throw new InvalidOperationException("Unexpected sign-in"));
        var release = await feed.CheckAsync(new Version(1, 3, 2), null, CancellationToken.None);
        Assert.Equal(new Version(1, 4, 0), release?.Version);
    }

    [Fact]
    public async Task ReleaseFeedHandlesMultipleReadsAndStillRejectsOversizeResponses()
    {
        using var client = new HttpClient(new PublicReleaseHandler(20_000));
        var feed = new GitHubUpdateFeed(client);
        var release = await feed.CheckAsync(new Version(1, 3, 2), null, CancellationToken.None);
        Assert.Equal(new Version(1, 4, 0), release?.Version);
        Assert.Equal(new string('x', 8000) + "\n…", release?.Notes);
        using var oversized = new HttpClient(new PublicReleaseHandler(1024 * 1024));
        await Assert.ThrowsAsync<InvalidDataException>(() => new GitHubUpdateFeed(oversized)
            .CheckAsync(new Version(1, 3, 2), null, CancellationToken.None));
    }

    [Fact]
    public async Task PrivateFeedRetriesOnceOnlyAfterAccessIsDenied()
    {
        var handler = new RestrictedFeedHandler();
        using var client = new HttpClient(handler);
        var feed = new GitHubUpdateFeed(client, _ => Task.FromResult<string?>("test"));
        Assert.Null(await feed.CheckAsync(new Version(1, 5, 0), null, CancellationToken.None));
        Assert.Equal(2, handler.Calls);
    }

    private sealed class RestrictedFeedHandler : HttpMessageHandler
    {
        internal int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (++Calls == 1)
            {
                Assert.Null(request.Headers.Authorization);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }
            Assert.Equal("Bearer test", request.Headers.Authorization?.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent("""{"draft":false,"prerelease":false,"tag_name":"v1.5.0"}""") });
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DownloadReportsCompletionOnlyAfterCheckingDigest(bool valid)
    {
        var bytes = new byte[256 * 1024];
        var digest = valid ? Convert.ToHexString(SHA256.HashData(bytes)) : new string('0', 64);
        using var client = new HttpClient(new AssetHandler(bytes));
        var feed = new GitHubUpdateFeed(client, _ => throw new InvalidOperationException("Unexpected sign-in"));
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".zip");
        var progress = new DownloadProgress();
        try
        {
            var work = feed.DownloadAsync(new(new Version(1, 5, 0), 1, bytes.Length, digest), null, file, CancellationToken.None, progress);
            if (valid) await work;
            else await Assert.ThrowsAsync<InvalidDataException>(() => work);
            Assert.Equal(valid ? new[] { 25, 50, 75, 100 } : new[] { 25, 50, 75 }, progress.Values);
        }
        finally { File.Delete(file); }
    }

    private sealed class DownloadProgress : IProgress<int>
    {
        public List<int> Values { get; } = [];
        public void Report(int value) => Values.Add(value);
    }

    [Fact]
    public async Task PublicReleaseCanBeCheckedWithoutCredentials()
    {
        using var client = new HttpClient(new PublicReleaseHandler());
        var release = await new GitHubUpdateFeed(client).CheckAsync(new Version(1, 3, 2), "", CancellationToken.None);
        Assert.Equal(new Version(1, 4, 0), release?.Version);
    }

    [Fact]
    public async Task PublicAssetCanBeVerifiedWithoutCredentials()
    {
        var payload = "test"u8.ToArray();
        using var client = new HttpClient(new AssetHandler(payload, request => Assert.Null(request.Headers.Authorization)));
        var destination = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            await new GitHubUpdateFeed(client).DownloadAsync(new(new Version(1, 4, 0), 7, payload.Length,
                Convert.ToHexString(SHA256.HashData(payload))), "", destination, CancellationToken.None);
            Assert.Equal(payload, File.ReadAllBytes(destination));
        }
        finally { File.Delete(destination); }
    }
    [Theory]
    [InlineData("v1.1.0", false, false, true)]
    [InlineData("v1.1.0", true, false, false)]
    [InlineData("v1.1.0", false, true, false)]
    [InlineData("v1.0.9", false, false, false)]
    [InlineData("v1.0.8", false, false, false)]
    [InlineData("v1.1.0-preview", false, false, false)]
    public void OffersOnlyNewerStableVersions(string tag, bool draft, bool prerelease, bool expected)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new
        {
            tag_name = tag, draft, prerelease, body = "Changes in this update.",
            assets = new[] { new { name = GitHubUpdateFeed.LegacyAssetName, state = "uploaded", id = 7, size = 123, digest = "sha256:" + new string('a', 64) } }
        });

        var release = GitHubUpdateFeed.ReadRelease(json, new Version(1, 0, 9, 0));
        Assert.Equal(expected, release is not null);
        if (expected) Assert.Equal("Changes in this update.", release!.Notes);
    }

    [Fact]
    public void CadencePackageWinsOverThePreviousVersionedName()
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new
        {
            tag_name = "v1.5.2", draft = false, prerelease = false,
            assets = new[]
            {
                new { name = "SourceSwitcher-v1.5.2-win-x64.zip", state = "uploaded", id = 1, size = 123, digest = "sha256:" + new string('a', 64) },
                new { name = "Cadence-v1.5.2-win-x64.zip", state = "uploaded", id = 2, size = 123, digest = "sha256:" + new string('a', 64) }
            }
        });
        Assert.Equal(2, GitHubUpdateFeed.ReadRelease(json, new Version(1, 5, 1))?.AssetId);
    }

    [Fact]
    public void PrefersTheVersionedPackageOverTheCompatibilityCopy()
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new
        {
            tag_name = "v1.3.1", draft = false, prerelease = false,
            assets = new[]
            {
                new { name = GitHubUpdateFeed.LegacyAssetName, state = "uploaded", id = 7, size = 123, digest = "sha256:" + new string('a', 64) },
                new { name = "SourceSwitcher-v1.3.1-win-x64.zip", state = "uploaded", id = 8, size = 123, digest = "sha256:" + new string('a', 64) }
            }
        });
        var release = GitHubUpdateFeed.ReadRelease(json, new Version(1, 3, 0));
        Assert.Equal(8, release?.AssetId);
    }

    [Theory]
    [InlineData(false, true, 1)]
    [InlineData(true, true, 2)]
    [InlineData(true, false, 1)]
    public void OnlyLiteInstallsPreferACompleteLiteAsset(bool preferLite, bool uploaded, int expectedId)
    {
        var digest = "sha256:" + new string('a', 64);
        var json = JsonSerializer.SerializeToUtf8Bytes(new
        {
            tag_name = "v1.5.7", draft = false, prerelease = false,
            assets = new[]
            {
                new { name = "Cadence-v1.5.7-win-x64.zip", state = "uploaded", id = 1, size = 100, digest },
                new { name = "Cadence-v1.5.7-win-x64-lite.zip", state = uploaded ? "uploaded" : "new", id = 2, size = 12, digest }
            }
        });
        var release = GitHubUpdateFeed.ReadRelease(json, new Version(1, 5, 6), preferLite);
        Assert.NotNull(release);
        Assert.Equal(expectedId, release.AssetId);
        Assert.Equal(expectedId == 2, release.Lite);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void UpdateRequiresTheExpectedRuntimeAndFolder(bool lite, bool bundled)
    {
        var directory = Directory.CreateTempSubdirectory("cadence-runtime-");
        try
        {
            var tray = typeof(PortableUpdateInstaller).Assembly;
            var version = tray.GetName().Version!;
            var number = version.ToString(3);
            var prefix = lite ? $"Cadence-{number}-win-x64-lite/" : $"SourceSwitcher-{number}-win-x64/";
            var zip = Path.Combine(directory.FullName, "update.zip");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                archive.CreateEntryFromFile(tray.Location, prefix + "WindowsSourceSwitcher.Tray.dll");
                foreach (var name in new[] { "Cadence.exe", "SourceSwitcher.exe", "WindowsSourceSwitcher.Tray.deps.json",
                    "WindowsSourceSwitcher.Tray.runtimeconfig.json" })
                    archive.CreateEntry(prefix + name);
                if (bundled) archive.CreateEntry(prefix + "coreclr.dll");
                using var marker = archive.CreateEntry(prefix + PortableUpdateInstaller.Marker).Open();
                marker.Write(Encoding.UTF8.GetBytes(number));
            }
            void Extract(bool asLite, string folder) => PortableUpdateInstaller.Extract(zip,
                Path.Combine(directory.FullName, folder), version, CancellationToken.None, asLite);
            Assert.Throws<InvalidDataException>(() => Extract(!lite, "wrong-folder"));
            if (lite == bundled) Assert.Throws<InvalidDataException>(() => Extract(lite, "wrong-runtime"));
            else Extract(lite, "valid");
        }
        finally { directory.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(4, true, true)]
    [InlineData(5, true, false)]
    [InlineData(4, false, false)]
    public async Task DownloadChecksSizeAndDigest(int size, bool correctHash, bool expected)
    {
        var payload = "test"u8.ToArray();
        var digest = correctHash ? Convert.ToHexString(SHA256.HashData(payload)) : new string('0', 64);
        using var client = new HttpClient(new AssetHandler(payload));
        var feed = new GitHubUpdateFeed(client);
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            var download = feed.DownloadAsync(new(new Version(1, 1, 0), 7, size, digest), "test", file, CancellationToken.None);
            if (expected)
            {
                await download;
                Assert.Equal(payload, File.ReadAllBytes(file));
            }
            else await Assert.ThrowsAsync<InvalidDataException>(() => download);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void ExtractionRejectsPathsOutsideTheStagedFolder()
    {
        var directory = Directory.CreateTempSubdirectory("source-switcher-update-");
        try
        {
            var zip = Path.Combine(directory.FullName, "update.zip");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                foreach (var path in new[] { "SourceSwitcher.exe", "../outside.txt", PortableUpdateInstaller.Marker })
                {
                    using var output = archive.CreateEntry("SourceSwitcher-1.1.0-win-x64/" + path).Open();
                    output.Write(Encoding.UTF8.GetBytes("data"));
                }
            Assert.Throws<InvalidDataException>(() => PortableUpdateInstaller.Extract(zip, Path.Combine(directory.FullName, "stage"),
                new Version(1, 1, 0), CancellationToken.None));
            Assert.False(File.Exists(Path.Combine(directory.FullName, "outside.txt")));
        }
        finally { directory.Delete(recursive: true); }
    }

    private sealed class AssetHandler(byte[] payload, Action<HttpRequestMessage>? inspect = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            inspect?.Invoke(request);
            Assert.Equal("api.github.com", request.RequestUri!.Host);
            Assert.Equal("application/octet-stream", Assert.Single(request.Headers.Accept).MediaType);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) });
        }
    }

    private sealed class PublicReleaseHandler(int noteLength = 0) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Null(request.Headers.Authorization);
            Assert.Equal("https://api.github.com/repos/EnzoChizari/source-switcher/releases/latest", request.RequestUri!.AbsoluteUri);
            var json = JsonSerializer.Serialize(new
            {
                tag_name = "v1.4.0", draft = false, prerelease = false, body = new string('x', noteLength),
                assets = new[] { new { name = "SourceSwitcher-v1.4.0-win-x64.zip", state = "uploaded", id = 7,
                    size = 123, digest = "sha256:" + new string('a', 64) } }
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }
}
