using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FoulFilterNet.Web.Flags;

/// <summary>
/// Other ways of cutting the clips, to look at beside today's: the evaluator's reports
/// in <c>flags/variants/&lt;name&gt;.json</c>, exactly as it wrote them.
/// </summary>
/// <remarks>
/// They are made by hand, while the service runs, so they are looked for at every read
/// and parsed again only when the file has changed. One that cannot be read is logged
/// and skipped: it must never stop a clip from being opened.
/// </remarks>
public sealed partial class FlagVariants
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    private readonly ConcurrentDictionary<string, Read> _read = new(StringComparer.Ordinal);
    private readonly string _directory;
    private readonly ILogger _logger;

    public FlagVariants(string directory, ILogger<FlagVariants> logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(logger);
        _directory = directory;
        _logger = logger;
    }

    /// <summary>
    /// How each report cuts <paramref name="flag"/>'s clip, by name. A report that lists
    /// the clip and no cuts says "cuts nothing"; one that does not list it is left out.
    /// </summary>
    public IReadOnlyList<FlagVariant> For(FlagRecord flag)
    {
        ArgumentNullException.ThrowIfNull(flag);

        string[] paths;
        try
        {
            paths = Directory.Exists(_directory) ? Directory.GetFiles(_directory, "*.json") : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogUnreadable(exception, _directory);
            return [];
        }

        var clip = flag.Id + FlagStore.ClipExtension;
        var variants = new List<FlagVariant>();
        foreach (var path in paths.Order(StringComparer.Ordinal))
        {
            if (Find(path) is { } report && report.Cuts.TryGetValue(clip, out var cuts))
            {
                variants.Add(
                    new FlagVariant(Path.GetFileNameWithoutExtension(path), report.Run, cuts)
                );
            }
        }

        return variants;
    }

    private Report? Find(string path)
    {
        try
        {
            var file = new FileInfo(path);
            var version = (file.LastWriteTimeUtc, file.Length);
            if (_read.TryGetValue(path, out var read) && read.Version == version)
            {
                return read.Report;
            }

            var report = Parse(path);
            _read[path] = new Read(version, report);
            return report;
        }
        // Not remembered: it may only be being written.
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogUnreadable(exception, path);
            return null;
        }
    }

    private Report? Parse(string path)
    {
        if (!Name().IsMatch(Path.GetFileNameWithoutExtension(path)))
        {
            LogBadName(path);
            return null;
        }

        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                // The evaluator may be about to write it again.
                FileShare.ReadWrite | FileShare.Delete
            );
            if (JsonSerializer.Deserialize<ReportFile>(stream, Options) is not { } report)
            {
                LogUnreadable(null, path);
                return null;
            }

            var clips = new Dictionary<string, IReadOnlyList<FlagCut>>(StringComparer.Ordinal);
            foreach (var fixture in report.FinalHits.Fixtures)
            {
                if (fixture is null)
                {
                    throw new JsonException("A fixture is null.");
                }

                // Those ignored too: a report made with `scored` sets aside what lies
                // outside it, and it was cut all the same.
                FlagCut[] cuts =
                [
                    .. fixture
                        .Reported.Concat(fixture.Ignored ?? [])
                        .OrderBy(cut => cut.Start)
                        .ThenBy(cut => cut.End),
                ];
                if (Array.Exists(cuts, cut => !IsStretch(cut)))
                {
                    throw new JsonException(
                        $"{fixture.File} has a cut that is no stretch of time."
                    );
                }

                clips[fixture.File] = cuts;
            }

            return new Report(
                new FlagVariantRun(
                    report.Run.Model,
                    report.Run.PriorityPadding,
                    report.Run.StartedAt
                ),
                clips
            );
        }
        catch (Exception exception)
            when (exception is JsonException or InvalidOperationException or NotSupportedException)
        {
            LogUnreadable(exception, path);
            return null;
        }
    }

    private static bool IsStretch(FlagCut cut) =>
        double.IsFinite(cut.Start) && double.IsFinite(cut.End) && cut.End >= cut.Start;

    [GeneratedRegex(@"\A[a-z0-9-]{1,40}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Name();

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Skipped {Path}: not a report of the evaluator's that can be read"
    )]
    private partial void LogUnreadable(Exception? exception, string path);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Skipped {Path}: a variant's name is 1 to 40 of a-z, 0-9 and '-'"
    )]
    private partial void LogBadName(string path);

    private sealed record Read((DateTime Written, long Length) Version, Report? Report);

    private sealed record Report(
        FlagVariantRun Run,
        IReadOnlyDictionary<string, IReadOnlyList<FlagCut>> Cuts
    );

    // The parts of FoulFilterNet.Evaluation's EvaluationReport that are wanted here.
    private sealed record ReportFile(RunPart Run, LevelPart FinalHits);

    private sealed record RunPart(
        string? Model = null,
        string? PriorityPadding = null,
        string? StartedAt = null
    );

    private sealed record LevelPart(IReadOnlyList<FixturePart?> Fixtures);

    private sealed record FixturePart(
        string File,
        IReadOnlyList<FlagCut> Reported,
        IReadOnlyList<FlagCut>? Ignored = null
    );
}

/// <summary>One report's cuts of one clip, in seconds from the clip's start.</summary>
public sealed record FlagVariant(string Name, FlagVariantRun Run, IReadOnlyList<FlagCut> Cuts);

/// <summary>What the report says it was made with.</summary>
/// <param name="Padding">The priority words' padding, in the evaluator's own words.</param>
/// <param name="StartedAt">As the evaluator wrote it.</param>
public sealed record FlagVariantRun(string? Model, string? Padding, string? StartedAt);
