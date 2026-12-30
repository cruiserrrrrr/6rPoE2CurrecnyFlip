using Exchange.Core.Localization;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Exchange.Infrastructure.Updates;

namespace Exchange.Desktop;

internal sealed record UpdatePlan(string Target, int ParentId, long ParentStarted, bool Probe = false);

internal static class UpdateRunner
{
    // Runs from the verified staging copy so the installed executable can close.
    public static async Task<int> RunAsync(string planFile)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(planFile))!;
        var receipt = Path.Combine(folder, "result.json");
        UpdateInstallation? install = null;
        Process? launched = null;
        UpdatePlan? plan = null;
        var parentExited = false;
        try
        {
            plan = JsonSerializer.Deserialize<UpdatePlan>(await File.ReadAllTextAsync(planFile), UpdatePackage.Json)
                ?? throw LocalizedError.Create(text => new InvalidDataException(text), "Shell.EmptyUpdatePlan");
            var stage = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar);
            var target = Path.GetFullPath(plan.Target).TrimEnd(Path.DirectorySeparatorChar);
            var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "6rFlip");
            if (target.Equals(stage, StringComparison.OrdinalIgnoreCase) || target.Equals(data, StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(Path.Combine(target, "6rFlip.exe"))) throw LocalizedError.Create(text => new InvalidDataException(text), "Shell.InvalidInstallFolder");
            var manifest = JsonSerializer.Deserialize<UpdateManifest>(await File.ReadAllTextAsync(Path.Combine(stage, UpdatePackage.ManifestName)), UpdatePackage.Json)
                ?? throw LocalizedError.Create(text => new InvalidDataException(text), "Shell.NoUpdateManifest");
            var update = new PreparedUpdate(stage, manifest);
            await UpdatePackage.VerifyAsync(update);
            // Signal only after this staged executable has started successfully.
            await File.WriteAllTextAsync(Path.Combine(folder, "ready"), "ready");
            try
            {
                using var parent = Process.GetProcessById(plan.ParentId);
                if (parent.StartTime.ToUniversalTime().Ticks != plan.ParentStarted) throw LocalizedError.Create(text => new InvalidDataException(text), "Shell.AppProcessChanged");
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                await parent.WaitForExitAsync(timeout.Token);
            }
            catch (ArgumentException) { /* Parent already exited. */ }
            parentExited = true;
            install = new(update, target, Path.Combine(folder, "previous-app"));
            await install.ApplyAsync();
            var acknowledgement = Path.Combine(folder, "started");
            var start = new ProcessStartInfo(Path.Combine(target, "6rFlip.exe")) { WorkingDirectory = target, UseShellExecute = false };
            start.ArgumentList.Add(plan.Probe ? "--update-probe" : "--update-ready");
            start.ArgumentList.Add(acknowledgement);
            launched = Process.Start(start) ?? throw LocalizedError.Create(text => new IOException(text), "Shell.NewVersionLaunchFailed");
            var deadline = DateTime.UtcNow.AddSeconds(40);
            while (!File.Exists(acknowledgement) && !launched.HasExited && DateTime.UtcNow < deadline) await Task.Delay(200);
            if (!File.Exists(acknowledgement)) throw LocalizedError.Create(text => new IOException(text), "Shell.NewVersionNoAck");
            await File.WriteAllTextAsync(receipt, JsonSerializer.Serialize(new { status = "installed", version = manifest.Version }));
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                if (launched is { HasExited: false }) { launched.Kill(entireProcessTree: true); await launched.WaitForExitAsync(); }
                // ApplyAsync also rolls back partial writes. Retry any pending
                // restoration here; never restart if restoration still fails.
                install?.Rollback();
                await File.WriteAllTextAsync(receipt, JsonSerializer.Serialize(new { status = "failed", error = LocalizedError.Message(ex) }));
                if (parentExited && plan is { Probe: false })
                    Process.Start(new ProcessStartInfo(Path.Combine(plan.Target, "6rFlip.exe")) { WorkingDirectory = plan.Target, UseShellExecute = true });
            }
            catch (Exception rollback)
            {
                await File.WriteAllTextAsync(receipt, JsonSerializer.Serialize(new { status = "rollback-failed", error = LocalizedError.Message(ex), rollback = LocalizedError.Message(rollback) }));
            }
            return 1;
        }
        finally { launched?.Dispose(); }
    }
}
