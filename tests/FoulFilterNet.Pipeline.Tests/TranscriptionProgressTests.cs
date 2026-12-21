namespace FoulFilterNet.Pipeline.Tests;

/// <summary>
/// How long a long job has left, as the CLI and the upload page show it.
/// Rounded to what a person would say: nobody needs the seconds of a
/// four-hour estimate.
/// </summary>
public sealed class WhenSayingHowLongIsLeft
{
    [Theory]
    [InlineData(0, "less than a minute left")]
    [InlineData(59, "less than a minute left")]
    [InlineData(60, "about 1 min left")]
    [InlineData(89, "about 1 min left")]
    [InlineData(90, "about 2 min left")]
    [InlineData(3569, "about 59 min left")]
    [InlineData(3570, "about 1 h 0 min left")]
    [InlineData(3600, "about 1 h 0 min left")]
    [InlineData(5000, "about 1 h 23 min left")]
    [InlineData(25200, "about 7 h 0 min left")]
    public void RoundsToTheMinute(int seconds, string expected) =>
        TranscriptionProgress.TimeLeft(TimeSpan.FromSeconds(seconds)).ShouldBe(expected);
}

/// <summary>
/// The share of a band a pass has reached, never past its end and never
/// back before its start.
/// </summary>
public sealed class WhenPlacingAWindowInItsBand
{
    [Theory]
    [InlineData(0, 4, 5)]
    [InlineData(1, 4, 13)]
    [InlineData(2, 4, 22)]
    [InlineData(3, 4, 31)]
    [InlineData(4, 4, 40)]
    [InlineData(1, 911, 5)]
    [InlineData(910, 911, 39)]
    [InlineData(0, 0, 40)]
    public void SpreadsTheWindowsAcrossIt(int done, int count, int expected) =>
        TranscriptionProgress.Percent(5, 40, done, count).ShouldBe(expected);
}
