using Exchange.Core.Localization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Exchange.Infrastructure.Updates;

public sealed record GitHubUpdate(Version Version, long AssetId, long Size, string Sha256);

// The caller disables redirects. Public releases need no credentials.
public sealed class GitHubUpdates(HttpClient http)
{
    public const string Repository = "cruiserrrrrr/6rPoE2CurrecnyFlip";
    public const string ReleasesPage = "https://github.com/" + Repository + "/releases";
    private const string Api = "https://api.github.com/repos/" + Repository;

    public async Task<GitHubUpdate?> CheckAsync(Version current, CancellationToken token = default)
    {
        using var request = ApiRequest(Api + "/releases?per_page=100", "application/vnd.github+json");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        CheckStatus(response);
        // Published previews are our release channel; /latest excludes them.
        await using var stream = await BoundedStreamAsync(response, 4_000_000, token);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        GitHubUpdate? newest = null;
        foreach (var release in json.RootElement.EnumerateArray())
        {
            if (release.GetProperty("draft").GetBoolean()) continue;
            var tag = release.GetProperty("tag_name").GetString() ?? "";
            Version version;
            try { version = UpdatePackage.ParseVersion(tag.StartsWith('v') ? tag[1..] : tag); }
            catch (InvalidDataException) { continue; }
            if (version <= current || (newest is not null && version <= newest.Version)) continue;
            var name = $"6rFlip-{version.ToString(3)}-win-x64.zip";
            foreach (var asset in release.GetProperty("assets").EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() != name || asset.GetProperty("state").GetString() != "uploaded") continue;
                var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() : null;
                if (digest is null || !System.Text.RegularExpressions.Regex.IsMatch(digest, "^sha256:[0-9a-fA-F]{64}$"))
                    throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.UpdateDigestMissing");
                var size = asset.GetProperty("size").GetInt64();
                if (size is <= 0 or > UpdatePackage.MaximumArchiveBytes) throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.UpdateSizeInvalid");
                newest = new(version, asset.GetProperty("id").GetInt64(), size, digest[7..]);
            }
        }
        return newest;
    }

    public async Task DownloadAsync(GitHubUpdate update, string destination,
        IProgress<int>? progress = null, CancellationToken token = default)
    {
        using var request = ApiRequest(Api + "/releases/assets/" + update.AssetId, "application/octet-stream");
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        try
        {
            for (var redirects = 0; (int)response.StatusCode is >= 300 and < 400; redirects++)
            {
                var location = response.Headers.Location;
                if (redirects >= 3 || location is null || !location.IsAbsoluteUri || location.Scheme != "https" ||
                    location.UserInfo.Length != 0 || !location.IsDefaultPort ||
                    !(location.Host == "release-assets.githubusercontent.com" || location.Host == "objects.githubusercontent.com" || location.Host == "github.com"))
                    throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.DownloadAddressInvalid");
                response.Dispose();
                using var redirected = new HttpRequestMessage(HttpMethod.Get, location);
                response = await http.SendAsync(redirected, HttpCompletionOption.ResponseHeadersRead, token);
            }
            CheckStatus(response);
            await using var input = await response.Content.ReadAsStreamAsync(token);
            await using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[81920];
                long total = 0;
                int count;
                while ((count = await input.ReadAsync(buffer, token)) != 0)
                {
                    total += count;
                    if (total > update.Size) throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.DownloadSizeMismatch");
                    await output.WriteAsync(buffer.AsMemory(0, count), token);
                    progress?.Report((int)(total * 100 / update.Size));
                }
                if (total != update.Size) throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.DownloadIncomplete");
            }
            if (!string.Equals(await UpdatePackage.HashAsync(destination, token), update.Sha256, StringComparison.OrdinalIgnoreCase))
                throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.DownloadDigestMismatch");
        }
        catch { if (File.Exists(destination)) File.Delete(destination); throw; }
        finally { response.Dispose(); }
    }

    private static HttpRequestMessage ApiRequest(string url, string accept)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("6rFlip-Updater/1.0");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        request.Headers.Add("X-GitHub-Api-Version", "2026-03-10");
        return request;
    }

    private static void CheckStatus(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw LocalizedError.Create(text => new HttpRequestException(text), "Engine.GitHubLimited");
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound)
            throw LocalizedError.Create(text => new HttpRequestException(text), "Engine.UpdateNotFound");
        response.EnsureSuccessStatusCode();
    }

    private static async Task<MemoryStream> BoundedStreamAsync(HttpResponseMessage response, int maximum, CancellationToken token)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        var result = new MemoryStream();
        var buffer = new byte[8192];
        int count;
        while ((count = await stream.ReadAsync(buffer, token)) != 0)
        {
            if (result.Length + count > maximum) { result.Dispose(); throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.GitHubTooLarge"); }
            result.Write(buffer, 0, count);
        }
        result.Position = 0;
        return result;
    }
}
