using Exchange.Core.Localization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Exchange.Infrastructure.Updates;

public sealed record UpdateFile(string Path, string Sha256);
public sealed record UpdateManifest(int Schema, string Version, IReadOnlyList<UpdateFile> Files);
public sealed record PreparedUpdate(string Directory, UpdateManifest Manifest);

public static class UpdatePackage
{
    public const string ManifestName = "update-manifest.json";
    public const long MaximumArchiveBytes = 600_000_000;
    public const long MaximumExpandedBytes = 2_000_000_000;
    public static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };
    private static readonly string[] Reserved = ["captures", "backups", "history", "updates", "workspace.json", "overlay.json", "capture-profile.json", "github-token.bin"];

    public static Version ParseVersion(string value)
    {
        if (!Regex.IsMatch(value, @"^\d{1,5}\.\d{1,5}\.\d{1,5}$") || !Version.TryParse(value, out var version))
            throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.UpdateVersionInvalid");
        return version;
    }

    public static string SafePath(string root, string relative)
    {
        // Apply Windows rules on every platform, including CI on Linux/macOS.
        var parts = relative.Replace('\\', '/').Split('/');
        if (parts.Length == 0 || parts.Any(p => string.IsNullOrWhiteSpace(p) || p is "." or ".." ||
            p.EndsWith(' ') || p.EndsWith('.') || p.Any(c => c < 32 || "<>:\"|?*".Contains(c)) ||
            Regex.IsMatch(p, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)", RegexOptions.IgnoreCase)) ||
            Reserved.Contains(parts[0], StringComparer.OrdinalIgnoreCase))
            throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.UpdatePathInvalid", relative);
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(fullRoot, Path.Combine(parts)));
        if (!path.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)) throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.UpdatePathEscape");
        RejectLinks(fullRoot);
        var current = fullRoot;
        foreach (var part in parts)
        {
            current = Path.Combine(current, part);
            RejectLinks(current);
        }
        return path;
    }

    private static void RejectLinks(string path)
    {
        if ((File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.UpdateSymlink");
    }

    public static async Task<PreparedUpdate> ExtractAsync(string archive, string destination, Version current,
        string? expectedSha256 = null, Version? expectedVersion = null, CancellationToken token = default)
    {
        if (new FileInfo(archive).Length is <= 0 or > MaximumArchiveBytes) throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.UpdateZipSize");
        if (expectedSha256 is not null && !string.Equals(await HashAsync(archive, token), expectedSha256, StringComparison.OrdinalIgnoreCase))
            throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.UpdateZipDigest");
        if (Directory.Exists(destination)) throw LocalizedError.Create(text => new IOException(text), "Engine.UpdateStagingExists");
        using var zip = ZipFile.OpenRead(archive);
        if (zip.Entries.Count is 0 or > 10_000 || zip.Entries.Sum(e => e.Length) > MaximumExpandedBytes)
            throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.UpdateTooLarge");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName.Replace('\\', '/').TrimEnd('/');
            _ = SafePath(destination, name);
            if (!names.Add(name) || ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000)
                throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.UpdateZipDuplicate");
        }
        var manifestEntry = zip.GetEntry(ManifestName) ?? throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.UpdateManifestMissing");
        if (manifestEntry.Length > 2_000_000) throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.ManifestTooLarge");
        UpdateManifest manifest;
        await using (var stream = manifestEntry.Open())
            manifest = await JsonSerializer.DeserializeAsync<UpdateManifest>(stream, Json, token) ?? throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.ManifestEmpty");
        Validate(manifest);
        var version = ParseVersion(manifest.Version);
        if (version <= current || (expectedVersion is not null && version != expectedVersion))
            throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.UpdateVersionMismatch");
        var files = zip.Entries.Where(e => !e.FullName.EndsWith('/') && !e.FullName.EndsWith('\\')).ToArray();
        if (!files.Select(e => e.FullName.Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase)
                .SetEquals(manifest.Files.Select(f => f.Path).Append(ManifestName)))
            throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.ManifestMismatch");
        Directory.CreateDirectory(destination);
        try
        {
            foreach (var entry in files)
            {
                token.ThrowIfCancellationRequested();
                var path = SafePath(destination, entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await using var input = entry.Open();
                await using var output = File.Create(path);
                await input.CopyToAsync(output, token);
            }
            var prepared = new PreparedUpdate(destination, manifest);
            await VerifyAsync(prepared, token);
            return prepared;
        }
        catch { Directory.Delete(destination, true); throw; }
    }

    public static void Validate(UpdateManifest manifest)
    {
        _ = ParseVersion(manifest.Version);
        if (manifest.Schema != 1 || manifest.Files is null || manifest.Files.Count is 0 or > 10_000 ||
            manifest.Files.Select(f => f.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() != manifest.Files.Count ||
            !manifest.Files.Any(f => f.Path == "6rFlip.exe") || !manifest.Files.Any(f => f.Path == "ocr-worker/6rFlip.Ocr.exe"))
            throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.ManifestInvalid");
        foreach (var file in manifest.Files)
            if (file.Path.Contains('\\') || file.Path.Equals(ManifestName, StringComparison.OrdinalIgnoreCase) ||
                !Regex.IsMatch(file.Sha256, "^[0-9a-fA-F]{64}$")) throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.ManifestEntryInvalid");
    }

    public static async Task VerifyAsync(PreparedUpdate update, CancellationToken token = default)
    {
        Validate(update.Manifest);
        foreach (var file in update.Manifest.Files)
            if (!string.Equals(await HashAsync(SafePath(update.Directory, file.Path), token), file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.UpdateFileDamaged", file.Path);
    }

    public static async Task<string> HashAsync(string path, CancellationToken token = default)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, token));
    }
}
