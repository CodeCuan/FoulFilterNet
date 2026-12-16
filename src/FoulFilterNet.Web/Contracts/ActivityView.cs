using System.Text.Json.Serialization;

namespace FoulFilterNet.Web.Contracts;

/// <summary>
/// The answer to <c>GET /activity</c>. Spelt in camelCase, unlike the rest of
/// this API's snake_case, because that is the contract docs/06-doorman-plan.md
/// fixed and Doorman is written against; the attributes override the host's
/// naming policy for this type only.
/// </summary>
/// <param name="LastRequestUtc">
/// The last request other than <c>/health</c> and <c>/activity</c>, or
/// startup. A <see cref="DateTimeKind.Utc"/> value, so it is written with a Z.
/// </param>
/// <param name="Busy">A job is queued or running, or a Watch Session is working.</param>
public sealed record ActivityView(
    [property: JsonPropertyName("lastRequestUtc")] DateTime LastRequestUtc,
    [property: JsonPropertyName("busy")] bool Busy
);
