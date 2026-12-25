namespace FoulFilterNet.Web.Flags;

/// <summary>A request that cannot be carried out, with the status and the sentence to answer it with.</summary>
public sealed class FlagRefusedException : Exception
{
    public FlagRefusedException() { }

    public FlagRefusedException(string message)
        : base(message) { }

    public FlagRefusedException(string message, Exception innerException)
        : base(message, innerException) { }

    public FlagRefusedException(int statusCode, string message)
        : base(message) => StatusCode = statusCode;

    /// <summary>The HTTP status; 400 unless said otherwise.</summary>
    public int StatusCode { get; } = StatusCodes.Status400BadRequest;
}
