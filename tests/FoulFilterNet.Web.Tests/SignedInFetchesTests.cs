using FoulFilterNet.Sources;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FoulFilterNet.Web.Tests;

// W21: whether yt-dlp fetches signed in is said once at startup, so a log shows
// which way a bot check should be read. GET /config does not carry it.

public sealed class WhenSignedInFetchesAreOn : IDisposable
{
    private const string Spec = @"firefox:C:\Users\me\AppData\Local\FoulFilterNet\firefox-profile";

    private readonly CapturingLoggerProvider _logs = new();
    private readonly (LogLevel Level, string Category, string Message)[] _entries;

    public WhenSignedInFetchesAreOn()
    {
        SignedInFetches.LogAtStartup(
            new SourcesOptions { CookiesFromBrowser = Spec },
            _logs.CreateLogger("test")
        );
        _entries = [.. _logs.Entries];
    }

    [Fact]
    public void SaysSoOnce() => _entries.ShouldHaveSingleItem();

    [Fact]
    public void SaysSoAtInformationLevel() => _entries[0].Level.ShouldBe(LogLevel.Information);

    [Fact]
    public void NamesWhereTheCookiesAreReadFrom() => _entries[0].Message.ShouldContain(Spec);

    [Fact]
    public void NamesTheSetting() =>
        _entries[0].Message.ShouldContain("Sources:CookiesFromBrowser");

    public void Dispose() => _logs.Dispose();
}

public sealed class WhenSignedInFetchesAreOff
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void SaysNothing(string? spec)
    {
        using var logs = new CapturingLoggerProvider();

        SignedInFetches.LogAtStartup(
            new SourcesOptions { CookiesFromBrowser = spec },
            logs.CreateLogger("test")
        );

        logs.Entries.ShouldBeEmpty();
    }

    [Fact]
    public void RejectsNullOptions() =>
        Should.Throw<ArgumentNullException>(() =>
            SignedInFetches.LogAtStartup(null!, NullLogger.Instance)
        );

    [Fact]
    public void RejectsANullLogger() =>
        Should.Throw<ArgumentNullException>(() =>
            SignedInFetches.LogAtStartup(new SourcesOptions(), null!)
        );
}

/// <summary>The real host reads the setting from configuration and logs it.</summary>
public sealed class WhenTheHostStartsWithSignedInFetches : IDisposable
{
    private const string Spec = "firefox:/data/firefox-profile";

    private readonly FoulFilterApplication _app = new();
    private readonly CapturingLoggerProvider _logs = new();

    public WhenTheHostStartsWithSignedInFetches()
    {
        using var factory = _app.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Sources:CookiesFromBrowser", Spec);
            builder.ConfigureLogging(logging => logging.AddProvider(_logs));
        });
        using var client = factory.CreateClient();
        client.GetAsync(new Uri("/health", UriKind.Relative)).GetAwaiter().GetResult().Dispose();
    }

    [Fact]
    public void LogsWhereTheCookiesAreReadFromOnce() =>
        _logs
            .Entries.Where(e => e.Message.Contains(Spec, StringComparison.Ordinal))
            .ShouldHaveSingleItem()
            .Level.ShouldBe(LogLevel.Information);

    public void Dispose()
    {
        _app.Dispose();
        _logs.Dispose();
    }
}
