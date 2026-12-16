using System.Globalization;

namespace Insights.Domain;

/// <summary>
/// [ADDED 2026-12-15] The one date format a report reader sees. [CHANGED 2026-12-16] DD-MMM-YYYY with
/// the month in capitals, 01-APR-2026 (user decision; was DD-MM-YYYY).
/// Internal dates (blob paths, SQL, idempotency keys) stay yyyy-MM-dd and must not use this.
/// </summary>
public static class ReaderDate
{
    public const string Format = "dd-MMM-yyyy";

    public static string Text(DateTime date) => date.ToString(Format, CultureInfo.InvariantCulture).ToUpperInvariant();

    /// <summary>"01-APR-2026 to 30-JUN-2026" - both days included.</summary>
    public static string Range(DateTime first, DateTime last) => $"{Text(first)} to {Text(last)}";
}
