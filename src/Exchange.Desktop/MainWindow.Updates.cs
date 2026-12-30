using Exchange.Desktop.Localization;
using Exchange.Core.Localization;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using Exchange.Desktop.Capture;
using Exchange.Infrastructure.Updates;
using Microsoft.Win32;

namespace Exchange.Desktop;

public partial class MainWindow
{
    private GitHubUpdate? availableUpdate;
    private PreparedUpdate? preparedUpdate;
    private bool updateBusy;
    private bool updateRestarting;
    private CancellationTokenSource? updateCancellation;
    private static Version CurrentVersion => new(typeof(App).Assembly.GetName().Version!.ToString(3));
    private string DataFolder => Path.GetDirectoryName(workspacePath)!;

    private void InitializeUpdates()
    {
        Loc.Text(UpdateVersion, () => L10n.Get("Shell.BetaVersion", CurrentVersion.ToString(3)));
        Closed += (_, _) => updateCancellation?.Cancel();
    }

    private static HttpClient UpdateHttp() => new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(10) };

    private async void CheckUpdateClick(object sender, RoutedEventArgs e)
    {
        if (updateBusy) return;
        await UpdateActionAsync(async token =>
        {
            Loc.Text(UpdateStatus, () => L10n.Get("Shell.CheckingReleases"));
            using var http = UpdateHttp();
            availableUpdate = await new GitHubUpdates(http).CheckAsync(CurrentVersion, token);
            preparedUpdate = null;
            InstallUpdateButton.Visibility = availableUpdate is null ? Visibility.Collapsed : Visibility.Visible;
            Loc.Content(InstallUpdateButton, () => L10n.Get("Shell.DownloadUpdate"));
            Loc.Text(UpdateStatus, () => availableUpdate is null ? L10n.Get("Shell.UpToDate") :
                L10n.Get("Shell.UpdateAvailable", availableUpdate.Version.ToString(3), availableUpdate.Size / 1_000_000));
        });
    }

    private async void InstallUpdateClick(object sender, RoutedEventArgs e)
    {
        if (updateBusy || captureBusy) return;
        if (preparedUpdate is not null)
        {
            updateRestarting = true;
            OverlayBody.IsEnabled = false;
            GlobalSettingsContent.IsEnabled = false;
            try { await UpdateActionAsync(_ => RestartForUpdateAsync()); }
            finally
            {
                updateRestarting = false;
                OverlayBody.IsEnabled = true;
                GlobalSettingsContent.IsEnabled = true;
            }
            return;
        }
        if (availableUpdate is null) return;
        await UpdateActionAsync(async token =>
        {
            var folder = NewUpdateFolder();
            var zip = Path.Combine(folder, "release.zip");
            using var http = UpdateHttp();
            var update = availableUpdate;
            await new GitHubUpdates(http).DownloadAsync(update, zip,
                new Progress<int>(value => Loc.Text(UpdateStatus, () => L10n.Get("Shell.DownloadingUpdate", update.Version.ToString(3), value))), token);
            Loc.Text(UpdateStatus, () => L10n.Get("Shell.VerifyingUpdate"));
            preparedUpdate = await UpdatePackage.ExtractAsync(zip, Path.Combine(folder, "app"), CurrentVersion, update.Sha256, update.Version, token);
            ShowPreparedUpdate();
        });
    }

    private async void InstallZipClick(object sender, RoutedEventArgs e)
    {
        if (updateBusy) return;
        var picker = new OpenFileDialog { Filter = L10n.Get("Shell.UpdateFileFilter") };
        if (picker.ShowDialog(DialogOwner) != true) return;
        await UpdateActionAsync(async token =>
        {
            Loc.Text(UpdateStatus, () => L10n.Get("Shell.VerifyingZip"));
            preparedUpdate = await UpdatePackage.ExtractAsync(picker.FileName, Path.Combine(NewUpdateFolder(), "app"), CurrentVersion, token: token);
            availableUpdate = null;
            ShowPreparedUpdate();
        });
    }

    private void ShowPreparedUpdate()
    {
        Loc.Content(InstallUpdateButton, () => L10n.Get("Shell.InstallRestart"));
        InstallUpdateButton.Visibility = Visibility.Visible;
        Loc.Text(UpdateStatus, () => L10n.Get("Shell.UpdateReady", preparedUpdate!.Manifest.Version));
    }

    private string NewUpdateFolder()
    {
        var folder = Path.Combine(DataFolder, "updates", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private async Task RestartForUpdateAsync()
    {
        if (preparedUpdate is not { } update) return;
        var target = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar);
        if (target.Equals(DataFolder, StringComparison.OrdinalIgnoreCase))
            throw LocalizedError.Create(text => new IOException(text), "Shell.SeparateInstall");
        var executable = Path.Combine(target, "6rFlip.exe");
        if (!File.Exists(executable)) throw LocalizedError.Create(text => new IOException(text), "Shell.WindowsUpdateOnly");
        // Fail before closing if the installation directory is not writable.
        var probe = Path.Combine(target, ".6rflip-update-" + Guid.NewGuid().ToString("N"));
        using (File.Create(probe)) { }
        File.Delete(probe);
        var folder = Path.GetDirectoryName(update.Directory)!;
        var dataBackup = Path.Combine(folder, "previous-data");
        Directory.CreateDirectory(dataBackup);
        SaveOverlayPreferences();
        foreach (var name in new[] { "workspace.json", "overlay.json", "capture-profile.json" })
            if (File.Exists(Path.Combine(DataFolder, name))) File.Copy(Path.Combine(DataFolder, name), Path.Combine(dataBackup, name), true);
        File.Delete(Path.Combine(folder, "ready"));
        File.Delete(Path.Combine(folder, "started"));
        var planFile = Path.Combine(folder, "plan.json");
        using var current = Process.GetCurrentProcess();
        await File.WriteAllTextAsync(planFile, JsonSerializer.Serialize(new UpdatePlan(target, current.Id, current.StartTime.ToUniversalTime().Ticks)));
        var start = new ProcessStartInfo(Path.Combine(update.Directory, "6rFlip.exe")) { WorkingDirectory = update.Directory, UseShellExecute = false };
        start.ArgumentList.Add("--apply-update"); start.ArgumentList.Add(planFile);
        using var runner = Process.Start(start) ?? throw LocalizedError.Create(text => new IOException(text), "Shell.UpdaterLaunchFailed");
        var deadline = DateTime.UtcNow.AddSeconds(40);
        Loc.Text(UpdateStatus, () => L10n.Get("Shell.StartingUpdate"));
        while (!File.Exists(Path.Combine(folder, "ready")) && !runner.HasExited && DateTime.UtcNow < deadline) await Task.Delay(200);
        if (!File.Exists(Path.Combine(folder, "ready")))
        {
            if (!runner.HasExited) { runner.Kill(); await runner.WaitForExitAsync(); }
            throw LocalizedError.Create(text => new IOException(text), "Shell.UpdaterNotStarted");
        }
        RapidCaptureReader.Stop();
        Application.Current.Shutdown();
    }

    private async Task UpdateActionAsync(Func<CancellationToken, Task> action)
    {
        updateBusy = true;
        CheckUpdateButton.IsEnabled = InstallZipButton.IsEnabled = InstallUpdateButton.IsEnabled = false;
        using var cancellation = new CancellationTokenSource();
        updateCancellation = cancellation;
        try { await action(cancellation.Token); }
        catch (OperationCanceledException) { Loc.Text(UpdateStatus, () => L10n.Get("Shell.UpdateCancelled")); }
        catch (Exception ex) { Loc.Text(UpdateStatus, () => LocalizedError.Message(ex)); }
        finally
        {
            updateCancellation = null;
            updateBusy = false;
            CheckUpdateButton.IsEnabled = InstallZipButton.IsEnabled = InstallUpdateButton.IsEnabled = true;
        }
    }

    private void ReleasesClick(object sender, RoutedEventArgs e) => OpenLocation(GitHubUpdates.ReleasesPage);
    private void DataFolderClick(object sender, RoutedEventArgs e) { Directory.CreateDirectory(DataFolder); OpenLocation(DataFolder); }
    private void OpenLocation(string location)
    {
        try { Process.Start(new ProcessStartInfo(location) { UseShellExecute = true }); }
        catch (Exception ex) { Error(ex); }
    }
}
