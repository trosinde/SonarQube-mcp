namespace SonarMcp.Core.Instances;

/// <summary>Traffic light of an instance: green, yellow (token expires soon), red (expired, 401, unreadable).</summary>
public enum StatusLevel
{
    Ok,
    Warning,
    Error,
}

/// <summary>Status of an instance's token as the Manager shows it.</summary>
public sealed record InstanceStatus(StatusLevel Level, string ExpiryText, string StatusText);

/// <summary>Classifies token expiry and the last authentication failure.</summary>
public static class ExpiryClassifier
{
    public const string NoToken = "no token";

    public static InstanceStatus Classify(Instance i, DateOnly today, bool tokenReadable = true)
    {
        if (!tokenReadable)
        {
            return new(StatusLevel.Error, ExpiryText(i, today), NoToken);
        }

        var days = DaysLeft(i, today);
        if (days < 0)
        {
            return new(StatusLevel.Error, "expired", i.LastAuthFailure is null ? "expired" : "401");
        }

        if (i.LastAuthFailure is not null)
        {
            return new(StatusLevel.Error, ExpiryText(i, today), "401");
        }

        if (days <= i.ReminderDays)
        {
            return new(StatusLevel.Warning, ExpiryText(i, today), "Replace token");
        }

        return new(StatusLevel.Ok, ExpiryText(i, today), "OK");
    }

    public static string ExpiryText(Instance i, DateOnly today) => DaysLeft(i, today) switch
    {
        null => "no expiry",
        < 0 => "expired",
        0 => "today",
        1 => "in 1 day",
        var d => $"in {d} days",
    };

    /// <summary>Days until the token expires, or null when no expiry is known.</summary>
    public static int? DaysLeft(Instance i, DateOnly today) =>
        i.TokenExpiresAt is { } e ? DateOnly.FromDateTime(e.LocalDateTime).DayNumber - today.DayNumber : null;
}
