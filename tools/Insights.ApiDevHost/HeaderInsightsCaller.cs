using Insights.Api;

namespace Insights.ApiDevHost;

/// <summary>
/// Stands in for RegTrack's authenticated principal by reading X-Insights-UserId.
///
/// [TRAP] THIS IS NOT AUTHENTICATION and must never be copied into the RegTrack API. A
/// client-supplied user id is the exact thing the IDOR guard exists to prevent - here it is
/// acceptable only because this host is local, disposable, and points at a non-production
/// database. In the real API, UserId comes from the validated token.
/// </summary>
internal sealed class HeaderInsightsCaller : IInsightsCaller
{
    public const string HeaderName = "X-Insights-UserId";

    public HeaderInsightsCaller(IHttpContextAccessor accessor, IConfiguration configuration)
    {
        var header = accessor.HttpContext?.Request.Headers[HeaderName].ToString();

        if (int.TryParse(header, out var fromHeader) && fromHeader > 0)
        {
            UserId = fromHeader;
            return;
        }

        UserId = configuration.GetValue<int>("Insights:DevUserId");

        if (UserId <= 0)
            throw new InvalidOperationException(
                $"No caller. Send {HeaderName}, or set Insights:DevUserId.");
    }

    public int UserId { get; }
}
