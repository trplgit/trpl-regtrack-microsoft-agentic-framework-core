using Insights.Domain;

namespace Insights.Data;

/// <summary>One report run to start (or attach to).</summary>
/// <param name="ReqId">
/// [ADDED 2026-09-14] The API-level fan-out request id (RunEndpoints.cs's reqId, one per POST
/// regardless of how many dimensions it fans out to) - forwarded into
/// InsightsReportOrchestrationInput.ReqId so every real LLM call this run makes can be tagged
/// with it for LangFuse session grouping (LangfuseSessionTaggingChatClient). Null for callers
/// with no such concept (PaidKeepWarmScheduler, the manual CLI trigger) - those fall back to
/// the DTFx run id itself, same as before this parameter existed.
/// </param>
/// <param name="WindowStart">
/// [ADDED 2026-09-25] The caller-resolved period-picker window start (ReportPeriodResolver.Resolve,
/// done in RunEndpoints against the request's Period string), forwarded into
/// InsightsReportOrchestrationInput.WindowStart. Trailing optional, same reasoning as every
/// other parameter added here - null for every existing call site. Must be supplied together
/// with <paramref name="WindowEnd"/> or not at all.
/// </param>
/// <param name="WindowEnd">See <paramref name="WindowStart"/>.</param>
public sealed record EnqueueRunRequest(
    int TenantId,
    string ReportType,
    InsightsScopeRequest Scope,
    string Period,
    int UserId,
    LlmCallPriority Priority = LlmCallPriority.Interactive,
    IReadOnlyList<string>? RequestedDimensions = null,
    string? ReqId = null,
    DateTime? WindowStart = null,
    DateTime? WindowEnd = null);

/// <summary>
/// Enqueues a paid report run. Kept as an interface for the same reason as
/// <see cref="IRunStatusReader"/> - the RegTrack API can serve API_CONTRACTS.md §3 without
/// taking a hard dependency on Durable Task in its own composition root; the DTFx-backed
/// implementation lives in Insights.Worker.
///
/// [TRAP] This interface performs NO authorisation and NO scope resolution. It answers "start
/// this run", not "may you ask for it" or "do you have anything in scope". The caller checks
/// tenant eligibility and resolves scope first, every request - this only enqueues.
/// </summary>
public interface IInsightsRunEnqueuer
{
    /// <summary>
    /// Starts (or attaches to an already-running) orchestration for this key, and returns the run
    /// id. The run id is DERIVED from (tenantId, scope, reportType, period) - not random - which
    /// is what makes a second call for the same key attach to the existing run instead of starting
    /// a duplicate (API_CONTRACTS.md §3 step 4, the one-active-run-per-key lock).
    ///
    /// <paramref name="priority"/> defaults to Interactive - every caller before priority lanes
    /// existed (RunEndpoints.cs's Generate click, InsightsRunOnceWorker's CLI trigger) IS a human
    /// waiting, so the default matches their actual meaning without those call sites needing to
    /// change. Only PaidKeepWarmScheduler passes Batch explicitly (design doc Sec.4.4).
    ///
    /// Placed AFTER <paramref name="cancellationToken"/>, not before it - <paramref
    /// name="cancellationToken"/> already had every existing call site passing it as a bare
    /// positional 6th argument; inserting a new optional parameter ahead of it would silently
    /// rebind those positional CancellationToken arguments onto this one instead (both optional,
    /// so the compiler would accept it - it just would not mean what the call site wrote).
    ///
    /// <paramref name="requestedDimensions"/> [ADDED 2026-09-09] - same trailing-optional
    /// reasoning as <paramref name="priority"/>, placed last so no existing positional call site
    /// shifts meaning. Only meaningful when <paramref name="reportType"/> is
    /// <c>DimensionSelectionComposition.ReportType</c> ("dimension_selection") - forwarded
    /// verbatim into <c>InsightsReportOrchestrationInput.RequestedDimensions</c>, null for every
    /// other report type exactly as before this parameter existed.
    /// </summary>
    Task<string> EnqueueAsync(EnqueueRunRequest request, CancellationToken cancellationToken = default);
}
