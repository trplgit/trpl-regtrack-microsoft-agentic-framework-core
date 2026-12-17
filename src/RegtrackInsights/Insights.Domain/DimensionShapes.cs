namespace Insights.Domain;

/*  The control_totals and rows shapes for the nine dimensions. Everything else in the
    six-result-set contract is shared - see DimensionContract.cs.

    CONVENTION: property names match the SQL column names exactly, because Dapper maps
    positionally-declared record parameters BY NAME. Renaming one here to read better in C#
    silently produces a default value instead of a mapping error, so don't.

    Columns carrying a closed vocabulary (RootKind, NodeType, TenantShape, ComparisonGrain)
    are parsed into the enums that already exist in this namespace, fail-closed, by the
    repository - see SqlDimensionRepository. Free-text labels that the SQL does not constrain
    (EngagementBand, QuadrantOverlay) stay strings deliberately: inventing an enum for them
    here would fail closed on a value the SQL is free to add.

    [TRAP] DECLARED WITH init PROPERTIES, NOT A POSITIONAL CONSTRUCTOR - deliberately.
    Every control_totals/rows SELECT in sql/05, 07-14 carries a leading `'xxx' AS ResultSet`
    label column (for a human reading raw output in SSMS) that none of these shapes declare.
    A positional record has ONLY the all-args constructor, so Dapper's strict constructor
    matching fails outright the moment the reader has one column the type does not - the exact
    bug that failed all 47 cases of DimensionRepositoryTests on 2026-08-20 (confirmed via a
    real UAT run, not a guess: "InvalidOperationException: A parameterless default constructor
    or one matching signature (...) is required"). An init-property record gets an implicit
    parameterless constructor, so Dapper falls back to set-by-name and silently ignores any
    reader column - ResultSet included - that has no matching property. Same fields, same
    types, same immutability; only the declaration shape changed. Keep new dimension shapes in
    this style, not positional, or the same bug returns silently.                             */

// ── Location (sql/05) ──────────────────────────────────────────────────────────────────

public sealed record LocationControlTotals
{
    public int ScopedInstances { get; init; }
    public int SumOfRows { get; init; }
    public bool Reconciled { get; init; }
    public int OverdueInstances { get; init; }
    public decimal TenantOverduePct { get; init; }
    public int BranchesReported { get; init; }
    public int ActiveBranchesInTenant { get; init; }
    public int BranchesWithNoObligations { get; init; }
    public int GhostEntities { get; init; }
    public decimal? TenantMedianClosureRatio { get; init; }
    public bool TenantIsOnboarding { get; init; }
    public int TenantCompletedEvents { get; init; }
    public int TenantOnTimeEvents { get; init; }
    public decimal? TenantOnTimePct { get; init; }
}

public sealed record LocationRow
{
    public int BranchID { get; init; }
    public string? BranchName { get; init; }
    public EntityNodeType? NodeType { get; init; }
    public EntityRootKind? RootKind { get; init; }
    public string? ApexName { get; init; }
    public int Instances { get; init; }
    public int Overdue { get; init; }
    public int Ownerless { get; init; }
    /// <summary>
    /// [FIX 2026-09-27, found live] The procedure's column is NoInstanceOwner (renamed at the SQL
    /// layer for the ownership_has_two_mechanisms reason), never "Ownerless" - Dapper maps by exact
    /// name, so <see cref="Ownerless"/> silently stayed 0 on every report. This write-only alias is
    /// what Dapper fills; the JSON the prompts read keeps the field name "Ownerless".
    /// </summary>
    public int NoInstanceOwner { init => Ownerless = value; }
    public int ImprisonmentInstances { get; init; }
    public int ImprisonmentOverdue { get; init; }
    public int CriticalInstances { get; init; }
    public int DistinctPerformers { get; init; }
    public int DistinctReviewers { get; init; }
    public int ClosureEventsLifetime { get; init; }
    public int ActiveChildren { get; init; }
    public decimal? OverduePct { get; init; }
    public decimal? OwnerlessPct { get; init; }
    /// <summary>[FIX 2026-09-27] Same as NoInstanceOwner above - the procedure's column name for <see cref="OwnerlessPct"/>.</summary>
    public decimal? NoInstanceOwnerPct { init => OwnerlessPct = value; }
    public decimal? ClosureRatio { get; init; }
    public int? OverdueRank { get; init; }
    // [FIX] StateID/StateName/PeerStateOverduePct/VsPeerStateNormPP: sql/05_dimension_location.sql
    // has computed these for a while (the peer_coverage_gap detector), but this record never
    // carried them - Dapper silently dropped the columns. Same class of gap as TenantOnTimePct.
    public int? StateID { get; init; }
    public string? StateName { get; init; }
    public decimal? PeerStateOverduePct { get; init; }
    public decimal? VsPeerStateNormPP { get; init; }
    public string? Flags { get; init; }
}

// ── Entity (sql/07) ────────────────────────────────────────────────────────────────────

/// <summary>
/// Constructed manually by SqlDimensionRepository.ReadEntityControlTotalsAsync from the raw
/// EntityControlTotalsRow (TenantShape/ComparisonGrain need enum parsing Dapper cannot do), so
/// this one stays a plain positional record - it is never Dapper-materialized directly.
/// </summary>
public sealed record EntityControlTotals(
    int ScopedInstances, int SumOfRows, bool Reconciled,
    int OverdueInstances, decimal TenantOverduePct,
    int NodesReported, int ActiveBranchesInTenant, int ApexEntityCount,
    EntityCountShape TenantShape, int? LargestApexInstances, decimal LargestApexSharePct,
    ComparisonGrain ComparisonGrain, string GrainReason);

/// <summary>
/// SubtreeInstances DOUBLE-COUNTS across ancestor levels by design - an instance appears in the
/// subtree of every node above it. Reconcile and sum on <see cref="DirectInstances"/> only.
/// </summary>
public sealed record EntityRow
{
    public int BranchID { get; init; }
    public string? BranchName { get; init; }
    public int? ParentID { get; init; }
    public int? ApexId { get; init; }
    public string? ApexName { get; init; }
    public EntityRootKind? RootKind { get; init; }
    public EntityNodeType? NodeType { get; init; }
    public int? Depth { get; init; }
    public int DirectInstances { get; init; }
    public int SubtreeInstances { get; init; }
    public int SubtreeOverdue { get; init; }
    public int SubtreeOwnerless { get; init; }
    public int SubtreeImprisonment { get; init; }
    public int ActiveChildren { get; init; }
    public decimal? SubtreeOverduePct { get; init; }
    public decimal? ApexSharePct { get; init; }
    public int? SubtreeOverdueRank { get; init; }
    public string? Flags { get; init; }
}

// ── Risk (sql/08) ──────────────────────────────────────────────────────────────────────

public sealed record RiskControlTotals
{
    public int ScopedInstances { get; init; }
    public int SumOfRows { get; init; }
    public bool Reconciled { get; init; }
    public int OverdueInstances { get; init; }
    public decimal TenantOverduePct { get; init; }
    /// <summary>[ADDED 2026-12-17] Due dates per RegTrack status (sql/v7 file 15); with Overdue they add up to <see cref="SumOfRows"/>.
    /// Null = the database still runs an older procedure, which is not the same as zero.</summary>
    public int? PendingForReview { get; init; }
    public int? Rejected { get; init; }
    public int? InProgress { get; init; }
    public int? NotYetDue { get; init; }
    public int? ClosedTimely { get; init; }
    public int? ClosedDelayed { get; init; }
    public int? NotApplicable { get; init; }
    public int? OtherStatus { get; init; }
    public int RiskLevelsReported { get; init; }
    public int RiskLevelsWithObligations { get; init; }
    public int CriticalRiskType { get; init; }
    public int ImprisonmentInstances { get; init; }
    public int? ImprisonmentOnCriticalInstances { get; init; }
    public decimal? ImprisonmentOnCriticalPct { get; init; }
}

public sealed record RiskRow
{
    public int RiskType { get; init; }
    public string? RiskLabel { get; init; }
    public int Instances { get; init; }
    public int Overdue { get; init; }
    public decimal? OverduePct { get; init; }
    public int Ownerless { get; init; }
    /// <summary>
    /// [FIX 2026-09-27, found live] The procedure's column is NoInstanceOwner (renamed at the SQL
    /// layer for the ownership_has_two_mechanisms reason), never "Ownerless" - Dapper maps by exact
    /// name, so <see cref="Ownerless"/> silently stayed 0 on every report. This write-only alias is
    /// what Dapper fills; the JSON the prompts read keeps the field name "Ownerless".
    /// </summary>
    public int NoInstanceOwner { init => Ownerless = value; }
    public int ImprisonmentInstances { get; init; }
    public int ImprisonmentOverdue { get; init; }
    public int BranchesCovered { get; init; }
    /// <summary>[ADDED 2026-12-17] Due dates per RegTrack status (sql/v7 file 15); with Overdue they add up to <see cref="Instances"/>.
    /// Null = the database still runs an older procedure, which is not the same as zero.</summary>
    public int? PendingForReview { get; init; }
    public int? Rejected { get; init; }
    public int? InProgress { get; init; }
    public int? NotYetDue { get; init; }
    public int? ClosedTimely { get; init; }
    public int? ClosedDelayed { get; init; }
    public int? NotApplicable { get; init; }
    public int? OtherStatus { get; init; }
    public decimal? VsTenantPP { get; init; }
    public string? Flags { get; init; }
}

// ── Nature (sql/09) ────────────────────────────────────────────────────────────────────

/// <summary>
/// <see cref="SumOfRows"/> plus <see cref="UntaggedInstances"/> equals <see cref="ScopedInstances"/>;
/// the rows alone do NOT. <see cref="UncategorisedInstances"/> is the Others bucket PLUS the
/// untagged - quoting either half alone understates the blindness by about half.
/// </summary>
public sealed record NatureControlTotals
{
    public int ScopedInstances { get; init; }
    /// <summary>
    /// [FIX 2026-09-25, found live] Was SumOfRows - sql/09's own column is CategorisedInstances,
    /// renamed there specifically because rows cover only instances WITH a nature, so a field
    /// called SumOfRows compared against ScopedInstances reads as a gap when it is a declared
    /// residual (CLAUDE.md 4a's own documented naming rule for this exact dimension). This C#
    /// property was never renamed to match, so it silently defaulted to 0 via Dapper's exact-name
    /// mapping - found live via a rigorous real-data review (control_totals showed "SumOfRows":0
    /// on a real 24-row Nature fetch) - and this exact field name is referenced directly in both
    /// the Nature composition and render prompts as a real field, so the render/compose agent was
    /// being told about a field that could never carry its real value.
    /// </summary>
    public int CategorisedInstances { get; init; }
    public bool Reconciled { get; init; }
    public int OverdueInstances { get; init; }
    public decimal TenantOverduePct { get; init; }
    public int TenantImprisonmentInstances { get; init; }
    public decimal TenantImprisonmentSharePct { get; init; }
    public int NaturesReported { get; init; }
    public int NaturesWithObligations { get; init; }
    public int RetiredNaturesStillInUse { get; init; }
    public int OthersBucketInstances { get; init; }
    public int UntaggedInstances { get; init; }
    public int UncategorisedInstances { get; init; }
    public decimal UncategorisedPct { get; init; }
    /// <summary>[2026-12-16] Recorded penalties over every due date counted, including ones with no
    /// nature. Null from a procedure older than sql/v7 13.</summary>
    public int? PenaltyRecordedInstances { get; init; }
    public decimal? PenaltyAmount { get; init; }
    public decimal? InterestAmount { get; init; }
    public decimal? PenaltyAndInterestAmount { get; init; }
    /// <summary>[ADDED 2026-12-17] Entered in RegTrack but not submitted yet (sql/v7 16); never part of the amounts
    /// above. Null from an older procedure, whose amounts above still mix both.</summary>
    public int? PenaltyPendingInstances { get; init; }
    public decimal? PenaltyPendingAmount { get; init; }
}

public sealed record NatureRow
{
    public int NatureId { get; init; }
    public string? NatureName { get; init; }
    public bool IsRetired { get; init; }
    public int Instances { get; init; }
    public int Overdue { get; init; }
    public decimal? OverduePct { get; init; }
    public int Ownerless { get; init; }
    /// <summary>
    /// [FIX 2026-09-27, found live] The procedure's column is NoInstanceOwner (renamed at the SQL
    /// layer for the ownership_has_two_mechanisms reason), never "Ownerless" - Dapper maps by exact
    /// name, so <see cref="Ownerless"/> silently stayed 0 on every report. This write-only alias is
    /// what Dapper fills; the JSON the prompts read keeps the field name "Ownerless".
    /// </summary>
    public int NoInstanceOwner { init => Ownerless = value; }
    public int ImprisonmentInstances { get; init; }
    public int ImprisonmentOverdue { get; init; }
    public int CriticalInstances { get; init; }
    public int BranchesCovered { get; init; }
    /// <summary>[2026-12-16] Due dates with a penalty or interest RECORDED on their newest transaction
    /// (sql/v7 13). Replaces the possible-penalty counts. Null = the older procedure, never "none".</summary>
    public int? PenaltyRecordedInstances { get; init; }
    public decimal? PenaltyAmount { get; init; }
    public decimal? InterestAmount { get; init; }
    public decimal? PenaltyAndInterestAmount { get; init; }
    /// <summary>[ADDED 2026-12-17] Entered in RegTrack but not submitted yet (sql/v7 16); never part of the amounts
    /// above. Null from an older procedure, whose amounts above still mix both.</summary>
    public int? PenaltyPendingInstances { get; init; }
    public decimal? PenaltyPendingAmount { get; init; }
    public decimal? ImprisonmentSharePct { get; init; }
    public int? OverdueRank { get; init; }
    public string? Flags { get; init; }
}

// ── Departments (sql/10) ───────────────────────────────────────────────────────────────

/// <summary>
/// <see cref="AssignedInstances"/> plus <see cref="UnassignedInstances"/> equals <see cref="ScopedInstances"/>.
/// Obligations carrying no department appear in no row, so every per-department figure excludes them.
///
/// [BUG FOUND LIVE, 2026-09-09] This property used to be named <c>SumOfRows</c>, matching every
/// other dimension's control-totals shape - but <c>sql/10_dimension_departments.sql</c> itself
/// deliberately renamed its OWN output column to <c>AssignedInstances</c> (CLAUDE.md Sec.4a's
/// residual-naming rule: "rows cover only instances WITH a DepartmentID, so a field called
/// SumOfRows compared against ScopedInstances reads as a gap when it is a declared residual" -
/// see that file's own comment on the column). Nobody renamed the C# property to match, so Dapper
/// (this record is materialized directly, no intermediate mapping row) silently left it at its
/// int default - 0 - on every real fetch since that SQL change, the exact same class of bug
/// DimensionShapes.cs's own file header warns about for a column with no matching property.
/// Confirmed live on tenant 29: a dimension_selection:Departments render correctly refused to
/// trust the value (real end-to-end honesty check working as designed) and flagged the
/// discrepancy in its own output rather than silently using the wrong number.
/// </summary>
public sealed record DepartmentsControlTotals
{
    public int ScopedInstances { get; init; }
    public int AssignedInstances { get; init; }
    public bool Reconciled { get; init; }
    public int OverdueInstances { get; init; }
    public decimal TenantOverduePct { get; init; }
    public int DepartmentsReported { get; init; }
    public int DepartmentsWithObligations { get; init; }
    public int UnassignedInstances { get; init; }
    public decimal UnassignedPct { get; init; }
    /// <summary>
    /// [FIX 2026-09-25, found live] Was TenantOwnerlessPct - sql/10's own column is
    /// TenantNoInstanceOwnerPct (renamed at the SQL layer at some point in the past for the same
    /// ownership_has_two_mechanisms precision reasons documented on that data_quality note), but
    /// this C# property was never renamed to match. Dapper's default mapping requires an exact
    /// name match, so this silently defaulted to 0 regardless of the real computed value - a
    /// systematic real-data review found this dead/always-wrong field (confirmed unused by any
    /// prompt or other C# code, so no report ever visibly showed a wrong number from it, but it
    /// would have been a landmine the moment anything started reading it).
    /// </summary>
    public int TenantNoInstanceOwnerInstances { get; init; }
    public decimal TenantNoInstanceOwnerPct { get; init; }
}

public sealed record DepartmentsRow
{
    public int DepartmentID { get; init; }
    public string? DepartmentName { get; init; }
    public int Instances { get; init; }
    public int Overdue { get; init; }
    public decimal? OverduePct { get; init; }
    public int Ownerless { get; init; }
    /// <summary>
    /// [FIX 2026-09-27, found live] The procedure's column is NoInstanceOwner (renamed at the SQL
    /// layer for the ownership_has_two_mechanisms reason), never "Ownerless" - Dapper maps by exact
    /// name, so <see cref="Ownerless"/> silently stayed 0 on every report. This write-only alias is
    /// what Dapper fills; the JSON the prompts read keeps the field name "Ownerless".
    /// </summary>
    public int NoInstanceOwner { init => Ownerless = value; }
    public decimal? OwnerlessPct { get; init; }
    /// <summary>[FIX 2026-09-27] Same as NoInstanceOwner above - the procedure's column name for <see cref="OwnerlessPct"/>.</summary>
    public decimal? NoInstanceOwnerPct { init => OwnerlessPct = value; }
    public int ImprisonmentInstances { get; init; }
    public int CriticalInstances { get; init; }
    public int DistinctUsers { get; init; }
    public int BranchesCovered { get; init; }
    public int? OverdueRank { get; init; }
    public string? Flags { get; init; }
}

// ── Act (sql/11) ───────────────────────────────────────────────────────────────────────

public sealed record ActControlTotals
{
    public int ScopedInstances { get; init; }
    public int SumOfRows { get; init; }
    public bool Reconciled { get; init; }
    public int OverdueInstances { get; init; }
    public decimal TenantOverduePct { get; init; }
    public int ActsReported { get; init; }
    public int DistinctActNames { get; init; }
    public int StatesCovered { get; init; }
    public int ActsSpanningMultipleStates { get; init; }
    public int UnlinkedInstances { get; init; }
    public decimal UnlinkedPct { get; init; }
    public int? LargestRegulatorId { get; init; }
    public int? LargestRegulatorInstances { get; init; }
    public decimal? LargestRegulatorSharePct { get; init; }
}

/// <summary>
/// One row is one Act IN ONE STATE - <see cref="State"/> is a column on the Act itself, so the
/// same law across states is several rows sharing <see cref="ActName"/>. That is what the
/// state-divergence detector groups on. <see cref="StartDate"/> is the "emerging law" proxy and
/// is NOT a confirmed classification - see the data_quality note before narrating adoption lag.
/// </summary>
public sealed record ActRow
{
    public int ActID { get; init; }
    public string? ActName { get; init; }
    public string? State { get; init; }
    public int? RegulatorID { get; init; }
    public int? CategoryId { get; init; }
    public int Instances { get; init; }
    public int Overdue { get; init; }
    public decimal? OverduePct { get; init; }
    public int ImprisonmentInstances { get; init; }
    public int BranchesCovered { get; init; }
    public DateTime? StartDate { get; init; }
    public int? OverdueRank { get; init; }
    public string? Flags { get; init; }
}

// ── Users (sql/12) ─────────────────────────────────────────────────────────────────────

/// <summary>
/// Users do NOT partition the instances: one obligation carries a performer AND a reviewer, so
/// <see cref="SumOfPerUserInstances"/> legitimately exceeds <see cref="ScopedInstances"/>.
/// Reconcile on <see cref="AssignedInstancesDistinct"/> plus <see cref="UnassignedInstances"/>.
/// Summing per-user counts is what produced an impossible 155% concentration during design -
/// never derive a share from the row sum.
/// </summary>
public sealed record UsersControlTotals
{
    public int ScopedInstances { get; init; }
    public int AssignedInstancesDistinct { get; init; }
    public bool Reconciled { get; init; }
    public int UnassignedInstances { get; init; }
    public int OverdueInstances { get; init; }
    public decimal TenantOverduePct { get; init; }
    public int UsersReported { get; init; }
    public int SumOfPerUserInstances { get; init; }
    public decimal? TenantMedianOnTimePct { get; init; }
    public decimal? TenantMedianPerformerLoad { get; init; }
    public int InstancesWithSoleReviewer { get; init; }
    /// <summary>
    /// [ADDED 2026-09-13] Tenant-wide median of (completion date - due date) in days, performer's
    /// own completed work only. Real ScheduleOn/Dated dates, confirmed live on tenant 1300.
    /// Events with an implausible (bulk-migration/backdated) gap over 365 days are excluded from
    /// this median - see <see cref="TimingOutliersExcluded"/>. Median, never a mean - see
    /// sql/12_dimension_users.sql's own honesty note.
    /// </summary>
    public decimal? TenantMedianDaysEarlyLate { get; init; }
    /// <summary>
    /// [ADDED 2026-09-13] Count of completed events tenant-wide excluded from every
    /// MedianDaysEarlyLate figure (tenant and per-user) for showing a gap over 365 days between
    /// due date and completion date. Cite verbatim in the Completion timing tab's caveat note.
    /// </summary>
    public int TimingOutliersExcluded { get; init; }
    /// <summary>
    /// [ADDED 2026-09-15] Distinct headcount of users with at least one Performer/Reviewer
    /// assignment - <see cref="UsersHeadcountCalculator"/> computes these deterministically in C#
    /// over the already-fetched <see cref="UsersRow"/> array (not a new SQL column - sql/12 was
    /// deliberately left untouched). Added because the render prompt already asked for a
    /// "Reviewer cover {performerUserCount}:{reviewerUserCount}" chip that no field actually
    /// backed - confirmed live the model was substituting a different, unrelated number instead
    /// of counting 300+ rows by hand, which an LLM cannot do reliably anyway.
    /// </summary>
    public int PerformerUserCount { get; init; }
    /// <summary>[ADDED 2026-09-15] See <see cref="PerformerUserCount"/>.</summary>
    public int ReviewerUserCount { get; init; }
    /// <summary>
    /// [ADDED 2026-10-07, BUG FOUND LIVE] sql/43's own A-CONC assertion already gives a real,
    /// SQL-computed percentage (top10_share_of_assigned_pct - "the top ten users by load touch
    /// X% of all assigned obligations") - but the RAW COUNT behind that percentage was never
    /// exposed as its own field, only buried inside the assertion's Value/OfN pair. A real render
    /// (Motul tenant 1926, Users run insights-1926-D6FB04C2F0D4C4DAB49C27383555F8DB039A628D203
    /// 73F0EB52F1E3FDDEA88A2, 2026-10-07) wrote "10 users touch 92.2% of 1,122 distinct assigned
    /// obligations" - the 92.2% and 1,122 are both real/traceable, but the implied headcount of
    /// obligations touched (percentage x denominator) is not a value that appears anywhere in the
    /// typed data, so ReportNumberTracer correctly refused it (UNTRACEABLE_NUMBERS). Cite this
    /// field verbatim for that number instead of deriving it - same bug class, same fix pattern,
    /// as Act/Entity/Nature/Risk/Departments/Internal's own LargestXInstances-style fields.
    /// </summary>
    public int Top10ConcentrationInstances { get; init; }
    /// <summary>[ADDED 2026-10-07] The real headcount behind "the top ten users" - 10 unless fewer
    /// than 10 users have any assignment at all (a small tenant). See
    /// <see cref="Top10ConcentrationInstances"/> - cite this instead of the prompt hardcoding "10".</summary>
    public int Top10ConcentrationUserCount { get; init; }
}

/// <summary>
/// <see cref="IsActive"/> is NOT IsDeleted. A deactivated account still holding live assignments
/// is the continuity risk this dimension exists to surface - never filter these out.
/// <see cref="EngagementBand"/> measures ADOPTION, never quality: on the reference tenant the
/// never-login band had the LOWEST overdue rate because those users are nominal reviewers.
/// </summary>
public sealed record UsersRow
{
    public long UserID { get; init; }
    public string? UserName { get; init; }
    public bool? IsActive { get; init; }
    public int Instances { get; init; }
    public int PerformerInstances { get; init; }
    public int ReviewerInstances { get; init; }
    /// <summary>
    /// RoleID outside {3,4} - e.g. RoleID 6, confirmed live on tenant 1403, not yet in
    /// DIMENSION_SPECS.md. Never blended into Performer/Reviewer - see sql/12's own trap note.
    /// </summary>
    public int OtherRoleInstances { get; init; }
    public int Overdue { get; init; }
    public decimal? OverduePct { get; init; }
    public int ImprisonmentInstances { get; init; }
    public int BranchesCovered { get; init; }
    public int Logins12m { get; init; }
    public string? EngagementBand { get; init; }
    public int CompletedEvents { get; init; }
    public int OnTimeEvents { get; init; }
    public decimal? OnTimePct { get; init; }
    public string? QuadrantOverlay { get; init; }
    /// <summary>
    /// [ADDED 2026-09-13] Median of (completion date - due date) in days over this user's own
    /// completed performer work (real ScheduleOn/Dated dates) - negative = typically early,
    /// positive = typically late. NULL means no qualifying completed event, never 0 - 0 is a
    /// real "right on the due date" reading and must not be confused with "no data".
    /// </summary>
    public decimal? MedianDaysEarlyLate { get; init; }
    /// <summary>
    /// [ADDED 2026-09-13] How many completed events <see cref="MedianDaysEarlyLate"/> is drawn
    /// from. NULL/0 means no reading - render templates must apply their own materiality floor
    /// (this dimension's template uses >= 5) before surfacing the median as a finding.
    /// </summary>
    public int? TimingSampleSize { get; init; }
    /// <summary>[ADDED 2026-09-13] Of <see cref="TimingSampleSize"/>, how many finished before the due date (DaysLate &lt; 0).</summary>
    public int? EarlyCount { get; init; }
    /// <summary>[ADDED 2026-09-13] Of <see cref="TimingSampleSize"/>, how many finished after the due date (DaysLate &gt; 0).</summary>
    public int? LateCount { get; init; }
    /// <summary>[ADDED 2026-09-13] Of <see cref="TimingSampleSize"/>, how many finished exactly on the due date (DaysLate = 0).</summary>
    public int? OnTimeCount { get; init; }
    /// <summary>
    /// [ADDED 2026-09-13] % of <see cref="TimingSampleSize"/> that finished early. DATE-based
    /// (DaysLate &lt; 0) - NOT the same population or definition as <see cref="OnTimePct"/>,
    /// which is STATUS-based. Never conflate the two.
    /// </summary>
    public decimal? EarlyPct { get; init; }
    public string? Flags { get; init; }
}

// ── Internal (sql/v7 file 14) ──────────────────────────────────────────────────────────

/// <summary>
/// [REPLACED 2026-12-16] The Internal report is about internal compliances only (Internal + Internal Checklist).
/// It used to compare statutory and internal compliances per location (sql/v7 file 04). Every count is a count of
/// due dates except the ones named Compliances, which count each compliance once. The status fields add up to
/// <see cref="TotalDueDates"/>; the procedure refuses to publish when they do not.
/// </summary>
public sealed record InternalControlTotals
{
    /// <summary>False = this user has no internal access in RegTrack, so every figure is zero for that reason only.</summary>
    public bool HasInternalAccess { get; init; }
    /// <summary>The user has access, but nothing is due in the period.</summary>
    public bool NothingDueInPeriod { get; init; }
    public bool Reconciled { get; init; }
    public int Compliances { get; init; }
    public int TotalDueDates { get; init; }
    /// <summary>Open, and the due date has passed.</summary>
    public int Overdue { get; init; }
    public decimal? OverduePct { get; init; }
    public int PendingForReview { get; init; }
    public int Rejected { get; init; }
    public int InProgress { get; init; }
    public int NotYetDue { get; init; }
    public int ClosedTimely { get; init; }
    public int ClosedDelayed { get; init; }
    public int NotApplicable { get; init; }
    public int OtherStatus { get; init; }
    public int OverdueOver90Days { get; init; }
    public int? OldestDaysOverdue { get; init; }
    /// <summary>Compliances with two or more due dates in the period that have already passed.</summary>
    public int CompliancesDueTwiceOrMore { get; init; }
    /// <summary>Of those, the ones with two or more due dates still overdue.</summary>
    public int RepeatOverdueCompliances { get; init; }
    public int RepeatOverdueDueDates { get; init; }
    /// <summary>Of <see cref="CompliancesDueTwiceOrMore"/>, the ones where every passed due date is still overdue.</summary>
    public int NeverDoneCompliances { get; init; }
    /// <summary>How many compliances the RepeatOverdue section lists (it is capped; the counts above are not).</summary>
    public int RepeatOverdueListed { get; init; }
    public int LocationsWithAccess { get; init; }
    public int LocationsWithDue { get; init; }
    public int LocationsWithOverdue { get; init; }
    public int Owners { get; init; }
    public int OwnersWithOverdue { get; init; }
}

/// <summary>
/// One item of one <see cref="Section"/>: ComplianceType, Location, Risk, Category, Owner, Department, DaysOverdue or
/// RepeatOverdue. The first six each hold every due date once, so they must never be added to each other.
/// </summary>
public sealed record InternalRow
{
    public string Section { get; init; } = "";
    public string RowKey { get; init; } = "";
    public string? ItemName { get; init; }
    /// <summary>RepeatOverdue: the compliance's location. Location: the entity it belongs to.</summary>
    public string? LocationName { get; init; }
    public string? PerformerName { get; init; }
    public string? RiskLabel { get; init; }
    public int Compliances { get; init; }
    public int TotalDueDates { get; init; }
    public int Overdue { get; init; }
    public int PendingForReview { get; init; }
    public int Rejected { get; init; }
    public int InProgress { get; init; }
    public int NotYetDue { get; init; }
    public int ClosedTimely { get; init; }
    public int ClosedDelayed { get; init; }
    public int NotApplicable { get; init; }
    public int OtherStatus { get; init; }
    public decimal? OverduePct { get; init; }
    public int OverdueOver90Days { get; init; }
    public int? OldestDaysOverdue { get; init; }
    public int RepeatOverdueCompliances { get; init; }
    public int CriticalOverdue { get; init; }
    public int HighOverdue { get; init; }
}

// ── Event (sql/v2/45, 2026-10-27) ──────────────────────────────────────────────────────

/// <summary>
/// [REPLACED 2026-10-27] Event now counts RegTrack's Detailed Report "Event Based" and "Event Based
/// Checklist" tabs: event-triggered compliance (Compliance.EventFlag = 1), one row per active due date
/// in the period, with the same scope/active-performer/overdue rules as every other dimension. It used
/// to count event SET-UPS (EventInstance) started in the period, which no RegTrack report shows and
/// which was almost always empty. <see cref="ScopedInstances"/> = distinct compliances,
/// <see cref="SumOfRows"/> = due dates (the rows sum to it, including the EventID 0 "Event not recorded"
/// row). <see cref="EventTypesNotTriggeredRecently"/> is a database fact only - events may be tracked
/// off-system, so that finding carries a narrative guard.
/// </summary>
public sealed record EventControlTotals
{
    public int ScopedInstances { get; init; }
    public int SumOfRows { get; init; }
    public bool Reconciled { get; init; }
    public int OverdueInstances { get; init; }
    public decimal TenantOverduePct { get; init; }
    public int ChecklistInstances { get; init; }
    public int ImprisonmentInstances { get; init; }
    public int ImprisonmentOverdue { get; init; }
    public int EventTypesReported { get; init; }
    public int UnlinkedInstances { get; init; }
    public int BranchesInScope { get; init; }
    public int BranchesWithEventWork { get; init; }
    public int BranchesWithoutEventWork { get; init; }
    public int EventTypesConfigured { get; init; }
    public int EventTypesNotTriggeredRecently { get; init; }
    public int ActivityWindowMonths { get; init; }
}

/// <summary>One event type (EventID 0 = due dates with no recorded event). Counts are due dates.</summary>
public sealed record EventRow
{
    public long EventID { get; init; }
    public string? EventName { get; init; }
    public int Instances { get; init; }
    public int Overdue { get; init; }
    public decimal? OverduePct { get; init; }
    public int ChecklistInstances { get; init; }
    public int ImprisonmentInstances { get; init; }
    public int ImprisonmentOverdue { get; init; }
    public int BranchesCovered { get; init; }
    public decimal? VsTenantPP { get; init; }
    public string? Flags { get; init; }
}

// ── Licence (sql/21) ───────────────────────────────────────────────────────────────────

/// <summary>
/// Grain is LICENCE TYPE, not branch - <see cref="LicenceControlTotals.ScopedLicences"/> counts
/// Lic_tbl_LicenseInstance rows, a different population from every other dimension's
/// ComplianceInstance-based ScopedInstances. Scope here is BRANCH-ONLY, not the full 2-D
/// (branch, category) pair every other dimension enforces - see the proc's own header for why.
/// </summary>
public sealed record LicenceControlTotals
{
    public int ScopedLicences { get; init; }
    public int TypedLicences { get; init; }
    public bool Reconciled { get; init; }
    public int TenantActiveLicences { get; init; }
    public int TenantExpiredLicences { get; init; }
    public decimal TenantExpiredPct { get; init; }
    // [ADDED sql/v2/26, 2026-09-30] Pre-summed tenant-wide totals for every OTHER status column -
    // found live (REQ-1085, tenant 1285): without these, the render/narrate agent had to sum
    // PendingForReview (or any other status) across every LicenseTypeID row itself for a tenant-
    // wide headline number, and dropped one row out of 108 (mostly zero) doing it in its head -
    // reported 8 when the real reconciled total was 9. Same fix class as TenantActiveLicences/
    // TenantExpiredLicences above: compute it once in SQL, never ask the model to sum rows.
    public int TenantExpiring { get; init; }
    public int TenantApplied { get; init; }
    public int TenantPendingForReview { get; init; }
    public int TenantRejected { get; init; }
    public int TenantApplicationRejected { get; init; }
    public int TenantTerminated { get; init; }
    public int TenantNotApplicable { get; init; }
    public int TenantOtherStatus { get; init; }
    public int LicenceTypesReported { get; init; }
    public int LicenceTypesWithLicences { get; init; }
    public int UntypedLicences { get; init; }
    // [2026-09-29] The report period (sql/v2/24): everything above counts only licences whose end date
    // falls in it. The All* figures are context across EVERY licence in the user's licence scope.
    public DateTime? WindowStart { get; init; }
    public DateTime? WindowEnd { get; init; }
    public int AllLicences { get; init; }
    public int AllActiveLicences { get; init; }
    public int AllExpiredLicences { get; init; }
}

public sealed record LicenceRow
{
    public int LicenseTypeID { get; init; }
    public string? LicenseTypeName { get; init; }
    public bool IsRetired { get; init; }
    public int TotalLicences { get; init; }
    // One column per label in the Status column of RegTrack's own licence report (sql/v2/23) -
    // they sum to TotalLicences. Not worked out from EndDate.
    public int ActiveLicences { get; init; }
    public int Expiring { get; init; }
    public int Expired { get; init; }
    public int Applied { get; init; }
    public int PendingForReview { get; init; }
    public int Rejected { get; init; }
    public int ApplicationRejected { get; init; }
    public int Terminated { get; init; }
    public int NotApplicable { get; init; }
    public int OtherStatus { get; init; }
    public int EndingNext30 { get; init; }
    public int BranchesCovered { get; init; }
    public decimal? ExpiredPct { get; init; }
    public int? OverdueRank { get; init; }
    public string? Flags { get; init; }
}

// ── Backlog aging (sql/22) ─────────────────────────────────────────────────────────────

/// <summary>
/// Overdue schedules bucketed by the FY they fell due in - always exactly 3 rows
/// (current_fy / previous_fy / older). Grain is the SCHEDULE (ComplianceScheduleOnID), not the
/// instance - one instance can carry overdue schedules in more than one bucket, so
/// <see cref="DistinctOverdueSchedules"/> is the reconciling total, never a distinct-instance count.
/// Overdue is a FLOW metric (RecentComplianceTransactionView drifts between runs) - never compare
/// this figure against a different run.
/// </summary>
public sealed record BacklogAgingControlTotals
{
    public int CustomerID { get; init; }
    public DateTime AsOfUtc { get; init; }
    public string CurrentFyLabel { get; init; } = string.Empty;
    public string PreviousFyLabel { get; init; } = string.Empty;
    public int SumOfRows { get; init; }
    public int DistinctOverdueSchedules { get; init; }
}

public sealed record BacklogAgingRow
{
    public string Bucket { get; init; } = string.Empty;
    public string? FYLabel { get; init; }
    public int OverdueCount { get; init; }
    public DateTime? OldestDueDate { get; init; }
    public DateTime? NewestDueDate { get; init; }
    public decimal? SharePct { get; init; }
}

// ── Timeliness by fiscal year (sql/23) ─────────────────────────────────────────────────

/// <summary>
/// Current-FY vs previous-FY on-time closure rate, anchored on ScheduleOn (due date), not the
/// completion date. Tenant-wide single fact, not a per-member breakdown - always exactly 2 rows
/// (current_fy / previous_fy). <see cref="OnTimePctCurrentFY"/>/<see cref="OnTimePctPreviousFY"/>
/// are NULL, never 0%, when that FY has zero completed events with a known Timeliness
/// classification - see CLAUDE.md non-negotiable #5, never a fabricated comparative.
/// </summary>
public sealed record TimelinessFYControlTotals
{
    public int CustomerID { get; init; }
    public DateTime AsOfUtc { get; init; }
    public string CurrentFyLabel { get; init; } = string.Empty;
    public string PreviousFyLabel { get; init; } = string.Empty;
    public int ClosuresCurrentFY { get; init; }
    public int ClosuresPreviousFY { get; init; }
    public decimal? OnTimePctCurrentFY { get; init; }
    public decimal? OnTimePctPreviousFY { get; init; }
    public decimal? YoyChangePP { get; init; }
    public string? FyTrend { get; init; }
}

public sealed record TimelinessFYRow
{
    public string FyBucket { get; init; } = string.Empty;
    public string FYLabel { get; init; } = string.Empty;
    public int CompletedEvents { get; init; }
    public int OnTimeEvents { get; init; }
    public decimal? OnTimePct { get; init; }
}

// ── Forward pipeline (sql/24) ──────────────────────────────────────────────────────────

/// <summary>
/// Schedules due in the next 90 days, bucketed into 5 fixed day-windows - real COUNTS only.
/// `predicted_at_risk` (design doc Sec.3.8's other field) is deliberately NOT built - it is a
/// projection with no defined model yet, never fabricated as a byproduct of these real counts.
/// Grain is the SCHEDULE (ComplianceScheduleOnID), same reconciliation trap as BacklogAging.
/// </summary>
public sealed record ForwardPipelineControlTotals
{
    public int CustomerID { get; init; }
    public DateTime AsOfUtc { get; init; }
    public int DueNext90d { get; init; }
    public int SumOfRows { get; init; }
}

public sealed record ForwardPipelineRow
{
    public string WindowLabel { get; init; } = string.Empty;
    public int MinDaysOut { get; init; }
    public int MaxDaysOut { get; init; }
    /// <summary>[ADDED 2026-12-15] The bucket's real first and last due date, DD-MMM-YYYY, worked out
    /// from the procedure's own as-of date (see <see cref="WithDates"/>) so the page has a timeline.</summary>
    public string? DueFrom { get; init; }
    public string? DueTo { get; init; }
    public int DueCount { get; init; }

    public static List<ForwardPipelineRow> WithDates(IEnumerable<ForwardPipelineRow> rows, DateTime asOf) =>
        rows.Select(r => r with
        {
            DueFrom = ReaderDate.Text(asOf.Date.AddDays(r.MinDaysOut)),
            DueTo = ReaderDate.Text(asOf.Date.AddDays(r.MaxDaysOut)),
        }).ToList();
}

// ── Evidence integrity (sql/25) ────────────────────────────────────────────────────────

/// <summary>
/// Closures with a step recorded before the closing entry in ComplianceTransaction (sql/v7 10; the
/// automatic Open entry never counts), a PROXY for a review step having happened - never for document evidence actually being
/// attached. <see cref="EvidenceInSql"/> is always false: document evidence lives in blob storage,
/// not this database, per design doc Sec.3.7's own explicit words. Always exactly 2 rows
/// (has_trail / single_row_only).
/// </summary>
public sealed record EvidenceIntegrityControlTotals
{
    public int CustomerID { get; init; }
    public DateTime AsOfUtc { get; init; }
    public int SumOfRows { get; init; }
    public int DistinctClosedSchedules { get; init; }
    public decimal? ClosuresWithReviewTrailPct { get; init; }
    public bool EvidenceInSql { get; init; }
}

public sealed record EvidenceIntegrityRow
{
    public string TrailBucket { get; init; } = string.Empty;
    public int ScheduleCount { get; init; }
}

// ── Forward risk (sql/26) ──────────────────────────────────────────────────────────────

/// <summary>
/// The 90-day window split into three SEGMENTS - not a forecast, a count of facts already true:
///   carried_forward = the obligation ALREADY has an open overdue schedule AND another occurrence
///                     due in the window. A known problem recurring.
///   clean_at_risk   = no existing overdue, but carries >=1 preventable risk factor (no owner,
///                     owner gone, branch stress). The actionable set.
///   healthy         = neither.
/// Grain is the distinct ComplianceInstance (<see cref="DueInWindow"/> = CarriedForward +
/// CleanAtRisk + Healthy). Deployed proc, live in prod - never modified from here.
/// </summary>
public sealed record ForwardRiskControlTotals
{
    /// <summary>[ADDED 2026-12-16] First day of the 90 (sql/v7 11). Null from the older procedure.</summary>
    public DateTime? AsOfUtc { get; init; }
    public int ScopedInstances { get; init; }
    public int HorizonDays { get; init; }
    public int DueInWindow { get; init; }
    public int SumOfRowsDue { get; init; }
    public bool Reconciled { get; init; }
    public int SchedulesInWindow { get; init; }
    public int CarriedForward { get; init; }
    public int CleanAtRisk { get; init; }
    public int Healthy { get; init; }
    public int PredictedAtRisk { get; init; }
    public int ImprisonmentNeedingAttention { get; init; }
    public decimal? TenantMedianBranchOverduePct { get; init; }
    public decimal? BranchStressThresholdPct { get; init; }
    public int BranchesReported { get; init; }
    public int BranchesWithNothingDue { get; init; }
    public bool ForwardWindowEmpty { get; init; }
    public string? Method { get; init; }
}

public sealed record ForwardRiskRow
{
    public int BranchID { get; init; }
    public string? BranchName { get; init; }
    public int DueInWindow { get; init; }
    public int CarriedForward { get; init; }
    public int CleanAtRisk { get; init; }
    public int Healthy { get; init; }
    public int ImprisonmentDue { get; init; }
    public int CriticalDue { get; init; }
    public decimal? CleanAtRiskPct { get; init; }
    public decimal? CarriedForwardPct { get; init; }
    public int? CleanAtRiskRank { get; init; }
    public string? Flags { get; init; }
}

// ── Coverage gaps (sql/27) ─────────────────────────────────────────────────────────────

/// <summary>
/// Peer-comparison review candidates, not violations - a branch is flagged when its labour
/// obligation count sits well below its peer group's median (peer key = state x establishment
/// class). Grain is the leaf branch. Deployed proc, live in prod - never modified from here.
/// </summary>
public sealed record CoverageGapsControlTotals
{
    public int LeafBranchesInScope { get; init; }
    public int PeerSetBranches { get; init; }
    public int PeerGroupsQualifying { get; init; }
    public int PeerGroupsTooSmall { get; init; }
    public int NearUniversalObligations { get; init; }
    public int Gaps { get; init; }
    public int SumOfRowGaps { get; init; }
    public bool Reconciled { get; init; }
    public int GapsFullConfidence { get; init; }
    public int GapsReducedConfidence { get; init; }
    public int BranchesWithGaps { get; init; }
    public int UnderConfiguredBranches { get; init; }
    public int UnknownNodeType { get; init; }
    public int ThresholdObligationsExcluded { get; init; }
    public decimal CoverageThreshold { get; init; }
    public int MinPeers { get; init; }
    public string? Method { get; init; }
}

public sealed record CoverageGapsRow
{
    public int BranchID { get; init; }
    public string? BranchName { get; init; }
    public int? StateID { get; init; }
    public int? NodeTypeId { get; init; }
    public string? Class { get; init; }
    public bool InPeerSet { get; init; }
    public int? PeerSetSize { get; init; }
    public int LabourObligations { get; init; }
    public decimal? PeerMedianObligations { get; init; }
    public decimal? PctOfPeerMedian { get; init; }
    public int Gaps { get; init; }
    public int GapsFullConfidence { get; init; }
    public int GapsReducedConfidence { get; init; }
    public bool UnderConfigured { get; init; }
    public int? GapRank { get; init; }
    public string? Flags { get; init; }
}
