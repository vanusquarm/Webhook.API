namespace Webhooks.API.Services;

/// <summary>
/// Matches event types against subscription patterns supporting wildcards.
/// </summary>
public class WildcardEventMatcher
{
    /// <summary>
    /// Checks if an event type matches a subscription pattern.
    /// 
    /// Examples:
    /// - Pattern "status.completed.*" matches "status.completed.mobilemoney"
    /// - Pattern "status.*.card" matches "status.failed.card"
    /// - Pattern "status.completed.mobilemoney" matches "status.completed.mobilemoney"
    /// - Pattern "status.completed.mobilemoney" does NOT match "status.failed.mobilemoney"
    /// </summary>
    public static bool Matches(string pattern, string eventType)
    {
        if (string.IsNullOrEmpty(pattern) || string.IsNullOrEmpty(eventType))
            return false;

        var patternParts = pattern.Split('.');
        var eventParts = eventType.Split('.');

        if (patternParts.Length != eventParts.Length)
            return false;

        for (int i = 0; i < patternParts.Length; i++)
        {
            if (patternParts[i] == "*")
                continue;

            if (patternParts[i] != eventParts[i])
                return false;
        }

        return true;
    }

    /// <summary>
    /// Gets all matching patterns from a list for a given event type.
    /// </summary>
    public static IEnumerable<string> FindMatches(IEnumerable<string> patterns, string eventType)
    {
        return patterns.Where(p => Matches(p, eventType));
    }
}
