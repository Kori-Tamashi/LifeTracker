using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using LifeTracker.Journal.Application;
using LifeTracker.Journal.Domain;

namespace LifeTracker.Journal.Infrastructure;

public sealed partial class WhisperJournalAudioTranscriber : IJournalAudioTranscriber
{
    private readonly string whisper;
    private readonly string detector;
    private readonly string speechModel;
    private readonly string vadModel;

    public WhisperJournalAudioTranscriber(string whisper, string detector, string speechModel, string vadModel)
    {
        this.whisper = RequireLocalFile(whisper);
        this.detector = RequireLocalFile(detector);
        this.speechModel = RequireLocalFile(speechModel);
        this.vadModel = RequireLocalFile(vadModel);
    }

    public async Task<string?> TranscribeAsync(string audioPath, CancellationToken ct)
    {
        var localAudio = RequireLocalFile(audioPath);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(30));
        var detection = await RunAsync(detector, ["-vm", vadModel, "-f", localAudio, "-np"], budget.Token);
        var result = SegmentCount().Match(detection);
        if (!result.Success || !int.TryParse(result.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var count))
        {
            throw new InvalidDataException("Speech detector returned no segment count.");
        }
        if (count == 0) { return null; }

        // Decode the original audio after VAD has established that speech is present.
        var transcript = (await RunAsync(whisper, ["-m", speechModel, "-f", localAudio, "-l", "auto", "-t", "4", "-nt"],
            budget.Token)).Trim();
        if (transcript.Length == 0) { return null; }
        JournalMessage.ValidateText(transcript);
        return transcript;
    }

    private static string RequireLocalFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path))
        {
            throw new ArgumentException("Expected an absolute path to a local file.", nameof(path));
        }
        return path;
    }

    private static async Task<string> RunAsync(string executable, string[] arguments, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments) { start.ArgumentList.Add(argument); }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start local speech processing.");
        var stdout = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = process.StandardError.ReadToEndAsync(ct);
        try
        {
            await process.WaitForExitAsync(ct);
            await Task.WhenAll(stdout, stderr);
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) { process.Kill(entireProcessTree: true); } }
            catch (InvalidOperationException) when (process.HasExited) { }
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }
        if (process.ExitCode != 0) { throw new InvalidOperationException("Local speech processing failed."); }
        return await stdout;
    }

    [GeneratedRegex(@"^Detected ([0-9]+) speech segments:", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex SegmentCount();
}
