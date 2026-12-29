using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Exchange.Core;
using Exchange.Desktop.Capture;
using Exchange.Infrastructure;

namespace Exchange.Desktop;

// Test data lives in a manifest, not in branches of the production recognizer.
// New real captures require only an image and a manually transcribed expectation.
internal static class OcrFixtureDiagnostics
{
    private sealed record Fixture(string Name, string File, string Have, string Want, string[] Available, string[] Competing);

    public static async Task<int> RunAsync(string folder, string manifest)
    {
        Directory.CreateDirectory(folder);
        var reports = new List<object>();
        var failures = 0;
        try
        {
            var cases = JsonSerializer.Deserialize<Fixture[]>(await File.ReadAllTextAsync(manifest),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? throw new InvalidDataException("Empty fixture manifest.");
            if (cases.Length == 0) throw new InvalidDataException("No fixture cases.");
            foreach (var test in cases)
            {
                var elapsed = Stopwatch.StartNew();
                var name = string.Concat(test.Name.Select(c => char.IsAsciiLetterOrDigit(c) || c == '-' ? c : '_'));
                var report = Path.Combine(folder, name + ".json");
                try
                {
                    var source = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(manifest))!, test.File));
                    var bitmap = new System.Windows.Media.Imaging.BitmapImage(new Uri(source));
                    var read = await AutomaticExchangeReader.TryReadAsync(bitmap);
                    await File.WriteAllTextAsync(report, JsonSerializer.Serialize(read));
                    if (read is null) throw new InvalidDataException("Exchange not located.");
                    if (!read.Note.StartsWith("RapidOCR /", StringComparison.Ordinal))
                        throw new InvalidDataException("Bundled worker did not pass: " + read.Note);
                    if (read.Have != test.Have || read.Want != test.Want)
                        throw new InvalidDataException($"Incorrect pair: {read.Have} / {read.Want}");
                    var expected = Parse("Available Trades\n" + string.Join('\n', test.Available) +
                        "\nCompeting Trades\n" + string.Join('\n', test.Competing));
                    var actual = Parse(read.Table);
                    static object[] Values(IEnumerable<BookRow> rows) => rows.Select(r => (object)(r.Ratio, r.Stock, r.Aggregate)).ToArray();
                    if (!Values(actual.Available).SequenceEqual(Values(expected.Available)) ||
                        !Values(actual.Competing).SequenceEqual(Values(expected.Competing)))
                        throw new InvalidDataException("Numbers or aggregate markers changed: " + read.Table);
                    reports.Add(new { test.Name, status = "passed", seconds = elapsed.Elapsed.TotalSeconds });
                }
                catch (Exception ex)
                {
                    failures++;
                    reports.Add(new { test.Name, status = "failed", error = ex.ToString(), seconds = elapsed.Elapsed.TotalSeconds });
                }
                await WriteReport();
            }
        }
        catch (Exception ex)
        {
            failures++;
            reports.Add(new { status = "failed", error = ex.ToString() });
        }
        await WriteReport();
        return failures == 0 ? 0 : 1;

        Task WriteReport() => File.WriteAllTextAsync(Path.Combine(folder, "result.json"),
            JsonSerializer.Serialize(new { status = failures == 0 ? "passed" : "failed", total = reports.Count, failures, cases = reports }));
    }

    private static BookSnapshot Parse(string text) => BookTextParser.Parse(text, "test-have", "test-want", "OCR test", DateTimeOffset.UtcNow);
}
