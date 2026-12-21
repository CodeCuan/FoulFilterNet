namespace FoulFilterNet.Media.Tests;

/// <summary>
/// L03: the graph goes to FFmpeg as a file, and the option that names the file
/// changed spelling in FFmpeg 7. This machine's 7.1.1 calls
/// <c>-filter_complex_script</c> deprecated; the container's Ubuntu 6.1.1 does
/// not know <c>-/filter_complex</c> at all.
/// </summary>
public class WhenChoosingHowToHandFFmpegAFilterScript
{
    private readonly string _modern;

    public WhenChoosingHowToHandFFmpegAFilterScript()
    {
        _modern = FilterScript.OptionFor(
            "ffmpeg version 7.1.1-full_build-www.gyan.dev Copyright (c) 2000-2025 the FFmpeg developers"
        );

        _modern.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void UsesTheFileFormOfTheOptionOnSevenOrLater() => _modern.ShouldBe("-/filter_complex");

    [Fact]
    public void UsesTheOldOptionOnTheContainersSixPointOne() =>
        FilterScript
            .OptionFor(
                "ffmpeg version 6.1.1-3ubuntu5 Copyright (c) 2000-2023 the FFmpeg developers"
            )
            .ShouldBe("-filter_complex_script");

    [Fact]
    public void ReadsAReleaseTagWithALeadingN() =>
        FilterScript.OptionFor("ffmpeg version n6.0 Copyright").ShouldBe("-filter_complex_script");

    [Fact]
    public void ReadsTheMajorVersionAsANumberNotAString() =>
        FilterScript.OptionFor("ffmpeg version 10.0 Copyright").ShouldBe("-/filter_complex");

    [Fact]
    public void TreatsAGitBuildAsModern() =>
        FilterScript
            .OptionFor("ffmpeg version N-118000-g0123abcd Copyright")
            .ShouldBe("-/filter_complex");

    [Fact]
    public void TreatsADatedBuildAsModern() =>
        FilterScript
            .OptionFor("ffmpeg version 2025-03-31-git-35c091f4b7-full_build-www.gyan.dev")
            .ShouldBe("-/filter_complex");

    [Fact]
    public void TreatsAnUnreadableBannerAsModern() =>
        FilterScript.OptionFor(string.Empty).ShouldBe("-/filter_complex");
}
