namespace SonarMcp.Core.Sonar;

public enum SonarErrorKind
{
    Unauthorized,
    Forbidden,
    NotFound,
    BadRequest,
    RateLimited,
    Unavailable,
    Timeout,
    Network,
    InvalidResponse,
}

/// <summary>A failed Web API call with an English message that says what to do.</summary>
public sealed class SonarApiException(SonarErrorKind kind, string message, int? status = null, Exception? inner = null)
    : Exception(message, inner)
{
    public SonarErrorKind Kind { get; } = kind;

    public int? Status { get; } = status;

    /// <summary>Text for the audit log's result column.</summary>
    public string ShortResult => Kind switch
    {
        SonarErrorKind.Unauthorized => "401 token invalid",
        SonarErrorKind.Forbidden => "403 no permission",
        SonarErrorKind.NotFound => "404 not found",
        SonarErrorKind.BadRequest => "400 bad request",
        SonarErrorKind.RateLimited => "429 rate limited",
        SonarErrorKind.Unavailable => "SonarQube unavailable",
        SonarErrorKind.Timeout => "timeout",
        SonarErrorKind.Network => "network error",
        _ => "invalid response",
    };
}
