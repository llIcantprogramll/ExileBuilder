using System.IO.Compression;
using System.Net;
using ExileBuilder.Engine;
using Xunit;

namespace ExileBuilder.Engine.Tests;

public class EngineSetupTests
{
    private sealed class ZipSite(byte[] zip, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public string? Requested { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requested = request.RequestUri!.ToString();
            return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(zip) });
        }
    }

    private static byte[] FakePobZip(bool valid = true)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry(valid ? "PathOfBuilding-2.69.1/src/Launch.lua" : "Something/readme.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("-- launch");
        }
        return memory.ToArray();
    }

    [Fact]
    public async Task InstallsTheReleaseAndMarksItsVersion()
    {
        var dest = Path.Combine(Path.GetTempPath(), "ks-setup-" + Guid.NewGuid().ToString("N"), "PathOfBuilding");
        var site = new ZipSite(FakePobZip());
        var stages = new List<string>();
        await EngineSetup.InstallAsync("v2.69.1", dest, new SyncProgress(p => stages.Add(p.Stage)), handler: site);
        Assert.Contains("archive/refs/tags/v2.69.1.zip", site.Requested);
        Assert.True(File.Exists(Path.Combine(dest, "src", "Launch.lua")));
        Assert.Equal("v2.69.1", EngineSetup.InstalledVersion(dest));
        Assert.Contains("Downloading", stages);
        Assert.Contains("Unpacking", stages);
        // No leftovers next to it.
        Assert.Single(Directory.GetDirectories(Path.GetDirectoryName(dest)!));
    }

    [Fact]
    public async Task RejectsADownloadThatIsNotPob()
    {
        var dest = Path.Combine(Path.GetTempPath(), "ks-setup-" + Guid.NewGuid().ToString("N"), "PathOfBuilding");
        await Assert.ThrowsAsync<EngineException>(() => EngineSetup.InstallAsync("v2.69.1", dest, handler: new ZipSite(FakePobZip(valid: false))));
        Assert.False(Directory.Exists(dest));
    }

    [Fact]
    public async Task ReportsAFailedDownload()
    {
        var dest = Path.Combine(Path.GetTempPath(), "ks-setup-" + Guid.NewGuid().ToString("N"), "PathOfBuilding");
        var ex = await Assert.ThrowsAsync<EngineException>(() => EngineSetup.InstallAsync("v9.9.9", dest, handler: new ZipSite([], HttpStatusCode.NotFound)));
        Assert.Contains("404", ex.Message);
    }

    private sealed class SyncProgress(Action<EngineSetup.Progress> report) : IProgress<EngineSetup.Progress>
    {
        public void Report(EngineSetup.Progress value) => report(value);
    }
}
