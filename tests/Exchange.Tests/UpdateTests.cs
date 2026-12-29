using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Exchange.Infrastructure;
using Exchange.Infrastructure.Updates;

namespace Exchange.Tests;

public sealed class UpdateTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "6rflip-update-tests-" + Guid.NewGuid().ToString("N"));
    public UpdateTests() => Directory.CreateDirectory(root);
    public void Dispose() => Directory.Delete(root, true);

    private async Task<string> PackageAsync(string version = "0.1.12", string? extra = null)
    {
        var zip = Path.Combine(root, Guid.NewGuid() + ".zip");
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
        var content = new Dictionary<string, string> { ["6rFlip.exe"] = "new-app", ["ocr-worker/6rFlip.Ocr.exe"] = "worker", ["licenses/license.txt"] = "license" };
        if (extra is not null) content[extra] = "unexpected";
        var files = content.Select(k => new UpdateFile(k.Key, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(k.Value))))).ToArray();
        content[UpdatePackage.ManifestName] = JsonSerializer.Serialize(new UpdateManifest(1, version, files), UpdatePackage.Json);
        foreach (var (name, value) in content)
        {
            var entry = archive.CreateEntry(name);
            await using var writer = new StreamWriter(entry.Open());
            await writer.WriteAsync(value);
        }
        return zip;
    }

    [Fact]
    public async Task InstallAndRollbackPreserveWorkspaceCapturesAndUnrelatedFiles()
    {
        var update = await UpdatePackage.ExtractAsync(await PackageAsync(), Path.Combine(root, "staged"), new(0, 1, 11));
        var target = Path.Combine(root, "installed");
        Directory.CreateDirectory(Path.Combine(target, "captures"));
        await File.WriteAllTextAsync(Path.Combine(target, "6rFlip.exe"), "previous-app");
        await File.WriteAllTextAsync(Path.Combine(target, "workspace.json"), "my 13 pairs");
        await File.WriteAllTextAsync(Path.Combine(target, "captures", "31.png"), "my screenshot");
        await File.WriteAllTextAsync(Path.Combine(target, "personal.txt"), "unrelated");
        var install = new UpdateInstallation(update, target, Path.Combine(root, "backup"));
        await install.ApplyAsync();
        Assert.Equal("new-app", await File.ReadAllTextAsync(Path.Combine(target, "6rFlip.exe")));
        Assert.Equal("my 13 pairs", await File.ReadAllTextAsync(Path.Combine(target, "workspace.json")));
        Assert.Equal("my screenshot", await File.ReadAllTextAsync(Path.Combine(target, "captures", "31.png")));
        Assert.Equal("unrelated", await File.ReadAllTextAsync(Path.Combine(target, "personal.txt")));
        install.Rollback();
        Assert.Equal("previous-app", await File.ReadAllTextAsync(Path.Combine(target, "6rFlip.exe")));
        Assert.False(File.Exists(Path.Combine(target, "ocr-worker", "6rFlip.Ocr.exe")));
        Assert.True(File.Exists(Path.Combine(target, "captures", "31.png")));
    }

    [Fact]
    public async Task PartialCopyFailureRollsBackAlreadyReplacedExecutable()
    {
        var update = await UpdatePackage.ExtractAsync(await PackageAsync(), Path.Combine(root, "staged"), new(0, 1, 11));
        var target = Path.Combine(root, "installed"); Directory.CreateDirectory(target);
        await File.WriteAllTextAsync(Path.Combine(target, "6rFlip.exe"), "previous-app");
        await File.WriteAllTextAsync(Path.Combine(target, "ocr-worker"), "file blocks directory");
        var install = new UpdateInstallation(update, target, Path.Combine(root, "backup"));
        await Assert.ThrowsAsync<IOException>(() => install.ApplyAsync());
        Assert.Equal("previous-app", await File.ReadAllTextAsync(Path.Combine(target, "6rFlip.exe")));
        Assert.Equal("file blocks directory", await File.ReadAllTextAsync(Path.Combine(target, "ocr-worker")));
    }

    [Theory]
    [InlineData("../outside.exe")]
    [InlineData("/outside.exe")]
    [InlineData("C:/outside.exe")]
    [InlineData("captures/keep.png")]
    [InlineData("workspace.json")]
    [InlineData("CON.txt")]
    [InlineData("ocr-worker/../../outside.exe")]
    public async Task UnsafeOrDataPathsAreRejectedBeforeExtraction(string extra)
    {
        var zip = await PackageAsync(extra: extra);
        var stage = Path.Combine(root, "staged");
        await Assert.ThrowsAsync<InvalidDataException>(() => UpdatePackage.ExtractAsync(zip, stage, new(0, 1, 11)));
        Assert.False(Directory.Exists(stage));
    }

    [Fact]
    public async Task HashMismatchAndDowngradeAreRejected()
    {
        var zip = await PackageAsync();
        await Assert.ThrowsAsync<InvalidDataException>(() => UpdatePackage.ExtractAsync(zip, Path.Combine(root, "bad-hash"), new(0, 1, 11), new string('0', 64)));
        await Assert.ThrowsAsync<InvalidDataException>(() => UpdatePackage.ExtractAsync(zip, Path.Combine(root, "old"), new(0, 1, 12)));
        await Assert.ThrowsAsync<InvalidDataException>(() => UpdatePackage.ExtractAsync(zip, Path.Combine(root, "wrong-version"), new(0, 1, 11), expectedVersion: new(0, 1, 13)));
    }

    [Fact]
    public async Task CorruptFileCannotReplaceInstalledApplication()
    {
        var update = await UpdatePackage.ExtractAsync(await PackageAsync(), Path.Combine(root, "staged"), new(0, 1, 11));
        await File.WriteAllTextAsync(Path.Combine(update.Directory, "6rFlip.exe"), "corrupt");
        var target = Path.Combine(root, "installed"); Directory.CreateDirectory(target);
        await File.WriteAllTextAsync(Path.Combine(target, "6rFlip.exe"), "previous-app");
        await Assert.ThrowsAsync<InvalidDataException>(() => new UpdateInstallation(update, target, Path.Combine(root, "backup")).ApplyAsync());
        Assert.Equal("previous-app", await File.ReadAllTextAsync(Path.Combine(target, "6rFlip.exe")));
    }

    [Fact]
    public async Task WorkspaceSaveKeepsPreviousDocumentBackup()
    {
        var path = Path.Combine(root, "workspace.json");
        var before = DemoData.Create(DateTimeOffset.UtcNow);
        await WorkspaceStore.WriteAsync(path, before);
        var original = await File.ReadAllTextAsync(path);
        await WorkspaceStore.WriteAsync(path, before with { Snapshots = before.Snapshots.Take(1).ToArray() });
        var backup = Assert.Single(Directory.GetFiles(Path.Combine(root, "backups")));
        Assert.Equal(original, await File.ReadAllTextAsync(backup));
        Assert.Single((await WorkspaceStore.ReadAsync(path)).Snapshots);
    }

    [Fact]
    public async Task PreviewReleaseCheckUsesNumericVersionAndSkipsDrafts()
    {
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.Equal("https://api.github.com/repos/cruiserrrrrr/6rPoE2CurrecnyFlip/releases?per_page=100", request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Headers.Authorization);
            return new(HttpStatusCode.OK) { Content = new StringContent("[" + Release("0.1.9") + "," + Release("0.1.12") + "," + Release("0.1.99", true) + "]") };
        }));
        var update = await new GitHubUpdates(http).CheckAsync(new(0, 1, 10));
        Assert.NotNull(update); Assert.Equal(new Version(0, 1, 12), update.Version);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(429)]
    public async Task PublicRepositoryFailureSuggestsRetryOrReleasePage(int code)
    {
        using var http = new HttpClient(new Handler(_ => new((HttpStatusCode)code)));
        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => new GitHubUpdates(http).CheckAsync(new(0, 1, 10)));
        Assert.Contains("Попробуй позже", exception.Message);
        Assert.DoesNotContain("токен", exception.Message);
    }

    [Fact]
    public async Task AssetDownloadAndRedirectUseNoCredentials()
    {
        var bytes = Encoding.UTF8.GetBytes("verified package");
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        using var http = new HttpClient(new Handler(request =>
        {
            if (request.RequestUri!.Host == "api.github.com")
            {
                Assert.Null(request.Headers.Authorization);
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new("https://release-assets.githubusercontent.com/package.zip");
                return redirect;
            }
            Assert.Null(request.Headers.Authorization);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        }));
        var path = Path.Combine(root, "download.zip");
        await new GitHubUpdates(http).DownloadAsync(new(new(0, 1, 12), 42, bytes.Length, hash), path);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task IncompleteDownloadIsRemoved()
    {
        using var http = new HttpClient(new Handler(_ => new(HttpStatusCode.OK) { Content = new StringContent("short") }));
        var path = Path.Combine(root, "download.zip");
        await Assert.ThrowsAsync<InvalidDataException>(() => new GitHubUpdates(http).DownloadAsync(new(new(0, 1, 12), 42, 100, new string('0', 64)), path));
        Assert.False(File.Exists(path));
    }

    private static string Release(string version, bool draft = false) => JsonSerializer.Serialize(new
    {
        tag_name = "v" + version, draft, prerelease = true,
        assets = new[] { new { name = $"6rFlip-{version}-win-x64.zip", state = "uploaded", id = 42, size = 100, digest = "sha256:" + new string('a', 64) } }
    });
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(respond(request));
    }
}
