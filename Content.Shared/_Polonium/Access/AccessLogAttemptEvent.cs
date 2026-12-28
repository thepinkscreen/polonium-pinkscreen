namespace Content.Shared._Polonium.Access;

/// <summary>
/// Raised on an access reader before it logs who used it.
/// Cancel it when the entity writes its own, more detailed log entries instead.
/// </summary>
[ByRefEvent]
public record struct AccessLogAttemptEvent
{
    /// <summary>
    /// Whether the entry is skipped.
    /// </summary>
    public bool Cancelled;
}
