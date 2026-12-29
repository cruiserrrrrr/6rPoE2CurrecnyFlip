using System.Text.Json;
using System.Text.Json.Serialization;
using Exchange.Core;

namespace Exchange.Infrastructure;

public static class WorkspaceStore
{
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static async Task<WorkspaceDocument> ReadAsync(string path, CancellationToken token = default)
    {
        if (new FileInfo(path).Length > 20_000_000) throw new InvalidDataException("Workspace exceeds 20 MB.");
        await using var stream = File.OpenRead(path);
        var doc = await JsonSerializer.DeserializeAsync<WorkspaceDocument>(stream, Json, token)
            ?? throw new InvalidDataException("Empty workspace.");
        doc.Validate();
        return doc;
    }

    public static async Task WriteAsync(string path, WorkspaceDocument document, CancellationToken token = default)
    {
        document.Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = File.Create(temporary))
                await JsonSerializer.SerializeAsync(stream, document, Json, token);
            if (File.Exists(path))
            {
                var backup = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "backups");
                Directory.CreateDirectory(backup);
                File.Copy(path, Path.Combine(backup, $"{Path.GetFileNameWithoutExtension(path)}-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}.json"));
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
