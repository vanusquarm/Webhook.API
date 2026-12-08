namespace Webhooks.API.Services;

public static class StringExtensions
{
    /// <summary>
    /// Truncates a string to a maximum length.
    /// </summary>
    public static string Truncate(this string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
            return value ?? string.Empty;

        return value.Length <= maxLength ? value : value.Substring(0, maxLength) + "...";
    }
}
