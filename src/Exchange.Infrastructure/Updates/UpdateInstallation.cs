using Exchange.Core.Localization;
namespace Exchange.Infrastructure.Updates;

// Replace only manifest-owned files, never the whole installation directory.
// This also preserves unrelated files when the app was extracted into Downloads.
public sealed class UpdateInstallation(PreparedUpdate update, string target, string backup)
{
    private readonly List<(string Target, string? Backup)> changed = [];

    public async Task ApplyAsync(CancellationToken token = default)
    {
        await UpdatePackage.VerifyAsync(update, token);
        if (Directory.Exists(backup)) throw LocalizedError.Create(text => new IOException(text), "Engine.BackupExists");
        Directory.CreateDirectory(backup);
        // Validate every destination before the first replacement.
        var files = update.Manifest.Files.Select(f => f.Path).Append(UpdatePackage.ManifestName).ToArray();
        foreach (var relative in files) _ = UpdatePackage.SafePath(target, relative);
        try
        {
            foreach (var relative in files)
            {
                token.ThrowIfCancellationRequested();
                var source = UpdatePackage.SafePath(update.Directory, relative);
                var destination = UpdatePackage.SafePath(target, relative);
                var saved = File.Exists(destination) ? UpdatePackage.SafePath(backup, relative) : null;
                if (saved is not null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
                    File.Copy(destination, saved);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                // Record before writing: even a partially copied file is restored.
                changed.Add((destination, saved));
                File.Copy(source, destination, true);
            }
        }
        catch { Rollback(); throw; }
    }

    public void Rollback()
    {
        List<Exception> errors = [];
        foreach (var (destination, saved) in changed.AsEnumerable().Reverse())
        {
            try
            {
                if (saved is not null) File.Copy(saved, destination, true);
                else if (File.Exists(destination)) File.Delete(destination);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors.Add(ex); }
        }
        if (errors.Count != 0) throw LocalizedError.Create(text => new AggregateException(text, errors), "Engine.RestoreFailed", backup);
        changed.Clear();
    }
}
