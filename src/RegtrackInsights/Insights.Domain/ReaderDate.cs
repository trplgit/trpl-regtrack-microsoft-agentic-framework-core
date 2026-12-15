using System.Globalization;

namespace Insights.Domain;

/// <summary>
/// [ADDED 2026-12-15] The one date format a report reader sees: DD-MM-YYYY (user decision).
/// Internal dates (blob paths, SQL, idempotency keys) stay yyyy-MM-dd and must not use this.
/// </summary>
public static class ReaderDate
{
    public const string Format = "dd-MM-yyyy";

    public static string Text(DateTime date) => date.ToString(Format, CultureInfo.InvariantCulture);

    /// <summary>"01-04-2026 to 30-06-2026" - both days included.</summary>
    public static string Range(DateTime first, DateTime last) => $"{Text(first)} to {Text(last)}";
}
