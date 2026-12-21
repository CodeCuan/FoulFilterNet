using FoulFilterNet.Domain;
using Microsoft.Extensions.Logging.Abstractions;

namespace FoulFilterNet.Transcription.Tests;

/// <summary>
/// L02: the engine names everything that changes what a window hears, so a
/// window saved under one configuration is never resumed under another. Built
/// without loading anything, like every other engine test that needs no GPU.
/// </summary>
public sealed class WhenAnEngineNamesWhatItHearsWith : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly TranscriptionOptions _options = new() { Model = "large-v3-turbo" };
    private readonly PriorityWordSource _words = new(
        PriorityWordList.FromLines(["fuck", "shit"]),
        "test"
    );
    private readonly string _key;

    public WhenAnEngineNamesWhatItHearsWith()
    {
        _key = KeyOf(_options, _words);

        _key.ShouldNotBeNullOrWhiteSpace();
    }

    public void Dispose() => _directory.Dispose();

    private string KeyOf(TranscriptionOptions options, PriorityWordSource? words) =>
        new WhisperNetEngine(
            options,
            new WhisperModelSource(_directory.Path),
            NullLogger<WhisperNetEngine>.Instance,
            words
        ).HearingKey;

    [Fact]
    public void IsTheSameForTheSameConfiguration() => KeyOf(_options, _words).ShouldBe(_key);

    [Fact]
    public void ChangesWithTheModel() =>
        KeyOf(_options with { Model = "base" }, _words).ShouldNotBe(_key);

    [Fact]
    public void ChangesWithTheLanguage() =>
        KeyOf(_options with { Language = "en" }, _words).ShouldNotBe(_key);

    [Fact]
    public void ChangesWhenThePriorityWordPassIsOff() =>
        KeyOf(_options, PriorityWordSource.None).ShouldNotBe(_key);

    [Fact]
    public void ChangesWithThePriorityWords() =>
        KeyOf(_options, _words with { Words = PriorityWordList.FromLines(["fuck"]) })
            .ShouldNotBe(_key);

    [Fact]
    public void ChangesWithTheSubWindowLength() =>
        KeyOf(_options with { PrioritySubWindowSeconds = 6.0 }, _words).ShouldNotBe(_key);

    [Fact]
    public void ChangesWithTheSubWindowStep() =>
        KeyOf(_options with { PrioritySubWindowStepSeconds = 2.0 }, _words).ShouldNotBe(_key);

    /// <remarks>
    /// Padding and the minimum cut shape the cuts made from a transcript, not
    /// what is heard, so windows heard before a padding change stay good.
    /// </remarks>
    [Fact]
    public void IgnoresThePriorityPadding() =>
        KeyOf(_options with { PriorityPaddingPre = 0.9 }, _words).ShouldBe(_key);

    [Fact]
    public void IgnoresTheSubWindowTuningWhenThePassIsOff() =>
        KeyOf(_options with { PrioritySubWindowSeconds = 6.0 }, PriorityWordSource.None)
            .ShouldBe(KeyOf(_options, PriorityWordSource.None));

    [Fact]
    public void IgnoresWhereTheWeightsLive() =>
        KeyOf(_options with { ModelDirectory = "elsewhere" }, _words).ShouldBe(_key);
}
