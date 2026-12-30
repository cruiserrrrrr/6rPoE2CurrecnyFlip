using Exchange.Core.Localization;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Exchange.Infrastructure;

public sealed class OcrWorkerClient(string executable, string? script = null) : IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private Process? process;
    private Task<string>? stderr;
    private long sequence;
    private bool disposed;

    public async Task<IReadOnlyList<OcrWordBox>> ReadAsync(string path, ScreenRegion region, double scale, bool brighten = false)
    {
        await gate.WaitAsync();
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (process is null || process.HasExited)
            {
                process?.Dispose();
                var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8 };
                if (script is not null) start.ArgumentList.Add(script);
                process = Process.Start(start) ?? throw LocalizedError.Create(text => new IOException(text), "Engine.OcrStartFailed");
                stderr = process.StandardError.ReadToEndAsync();
            }
            var id = ++sequence;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { id, path,
                region = new[] { region.X, region.Y, region.Width, region.Height }, scale, brighten }).AsMemory(), timeout.Token);
            await process.StandardInput.FlushAsync(timeout.Token);
            var line = await process.StandardOutput.ReadLineAsync(timeout.Token) ?? throw LocalizedError.Create(text => new IOException(text), "Engine.OcrNoResponse");
            using var response = JsonDocument.Parse(line);
            if (response.RootElement.GetProperty("id").GetInt64() != id) throw LocalizedError.Create(text => new IOException(text), "Engine.OcrResponseId");
            if (response.RootElement.TryGetProperty("error", out var error)) throw new IOException(error.GetString());
            return JsonSerializer.Deserialize<OcrWordBox[]>(response.RootElement.GetProperty("words")) ?? [];
        }
        catch
        {
            Stop();
            throw;
        }
        finally { gate.Release(); }
    }

    private void Stop()
    {
        if (process is null) return;
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        process.Dispose(); process = null;
        // Observe the drain task even when the child is killed during shutdown.
        if (stderr is not null) _ = stderr.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
    }

    public void Dispose() { disposed = true; Stop(); }
}
