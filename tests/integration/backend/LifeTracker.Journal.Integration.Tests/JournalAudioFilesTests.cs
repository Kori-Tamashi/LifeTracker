using LifeTracker.Journal.Infrastructure;
using Xunit;

namespace LifeTracker.Journal.Tests;

public sealed partial class SqliteJournalTests
{
    [Fact]
    public async Task StagedAudioIsStableAcrossRepeatedAndConcurrentIntake()
    {
        var files = new JournalAudioFiles(ProfileRoot);
        var audio = Convert.FromHexString(
            "524946462600000057415645666d74201000000001000100803e0000007d00000200100064617461020000000000");
        var digests = await Task.WhenAll(files.StageAsync(audio, Ct), files.StageAsync(audio, Ct));

        Assert.Equal(digests[0], digests[1]);
        Assert.Equal(audio, await File.ReadAllBytesAsync(new JournalAudioFiles(ProfileRoot).Resolve(digests[0]), Ct));
        Assert.Throws<ArgumentException>(() => files.Resolve("../journal.wav"));
        await Assert.ThrowsAsync<ArgumentException>(() => files.StageAsync(audio.AsMemory(0, audio.Length - 1), Ct));
    }

    [Fact]
    public async Task CleanupRetainsActiveAudioAndRemovesTheEmptyDirectory()
    {
        var files = new JournalAudioFiles(ProfileRoot);
        var audio = Convert.FromHexString(
            "524946462600000057415645666d74201000000001000100803e0000007d00000200100064617461020000000000");
        var digest = await files.StageAsync(audio, Ct);
        var file = files.Resolve(digest);

        files.RemoveUnreferenced(new HashSet<string> { digest }, Ct);
        Assert.True(File.Exists(file));

        files.RemoveUnreferenced(new HashSet<string>(), Ct);
        Assert.False(Directory.Exists(Path.GetDirectoryName(file)));
    }

    [Theory]
    [InlineData(0, "exit 1", null)]
    [InlineData(1, "printf '   \n'", null)]
    [InlineData(1, "printf 'Synthetic transcription\n'", "Synthetic transcription")]
    public async Task VoiceTranscriberHandlesEmptyOutput(int segments, string decoderCommand, string? expected)
    {
        if (OperatingSystem.IsWindows()) { return; }

        var detector = Path.Combine(root, "detect-speech");
        var decoder = Path.Combine(root, "decode-speech");
        var model = Path.Combine(root, "test-model");
        var audio = Path.Combine(root, "test-audio");
        await File.WriteAllTextAsync(detector, $"#!/bin/sh\nprintf 'Detected {segments} speech segments:\n'\n", Ct);
        await File.WriteAllTextAsync(decoder, "#!/bin/sh\n" + decoderCommand + "\n", Ct);
        await File.WriteAllTextAsync(model, "", Ct);
        await File.WriteAllTextAsync(audio, "", Ct);
        var executableMode = UnixFileMode.UserRead | UnixFileMode.UserExecute;
        File.SetUnixFileMode(detector, executableMode);
        File.SetUnixFileMode(decoder, executableMode);

        var transcriber = new WhisperJournalAudioTranscriber(decoder, detector, model, model);

        Assert.Equal(expected, await transcriber.TranscribeAsync(audio, Ct));
    }

}
