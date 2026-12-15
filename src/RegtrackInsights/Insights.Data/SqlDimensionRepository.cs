using System.Data;
using System.Diagnostics;
using Dapper;
using Insights.Domain;
using Microsoft.Data.SqlClient;

namespace Insights.Data;

/// <inheritdoc cref="IDimensionRepository"/>
public sealed class SqlDimensionRepository(string connectionString) : IDimensionRepository
{
    /*  Each dimension owns a block of ten error numbers, allocated uniformly:
            base + 0  SCOPE DENIED
            base + 1  RECONCILIATION FAILED
            base + 2  DICTIONARY / MASTER DATA GAP
        That uniformity is deliberate - it is why one translation helper covers all nine
        instead of nine bespoke catch blocks. If a new dimension is added, keep the scheme.  */
    private const int LocationErrorBase    = 51030;
    private const int EntityErrorBase      = 51050;
    private const int RiskErrorBase        = 51060;
    private const int NatureErrorBase      = 51070;
    private const int DepartmentsErrorBase = 51080;
    private const int ActErrorBase         = 51090;
    private const int UsersErrorBase       = 51100;
    private const int InternalErrorBase    = 51110;
    private const int EventErrorBase       = 51120;
    private const int LicenceErrorBase     = 51160;
    private const int CoverageGapsErrorBase = 51200;

    /*  Measured: 30s on a large tenant, and the largest tenant in the estate carries ~1.49M
        past-due schedules and has not been timed. The default 30s command timeout would fail
        those runs, so it is raised here rather than left to surface as a transient error the
        caller cannot distinguish from a real fault. This contradicts the spec's "SQL -
        negligible" estimate; treat the estimate as the thing that is wrong.                  */
    private const int DimensionCommandTimeoutSeconds = 300;

    /*  [FIX 2026-09-25] Moved off the clean errorBase/+1/+2 convenience overload - the new
        window-guard code (51032) lands exactly on LocationErrorBase+2, which the convenience
        overload reserves for dictionary-gap. Location has no real dictionary-gap code of its
        own - EXEC usp_Insights_AssertStatusCoverage covers that path, same as every other
        dimension - so dictionaryGapCodes is empty and the window code joins reconciliationCodes,
        same treatment already given to Act/Event.                                              */
    public Task<DimensionResult<LocationControlTotals, LocationRow>> GetLocationAsync(
        int userId, int customerId, DateTime windowStart, DateTime windowEnd, DateTime? asOf = null, CancellationToken cancellationToken = default) =>
        ExecuteAsync<LocationControlTotals, LocationRow>(
            "Location", "dbo.usp_Insights_Dimension_Location",
            scopeDeniedCode: LocationErrorBase,
            reconciliationCodes: [LocationErrorBase + 1, LocationErrorBase + 2],
            dictionaryGapCodes: [],
            userId, customerId,
            new { UserID = userId, CustomerID = customerId, WindowStart = windowStart, WindowEnd = windowEnd, AsOf = asOf },
            null, cancellationToken);

    /*  [FIX 2026-09-25] Moved off the clean errorBase/+1/+2 convenience overload - the new
        window-guard code (51052) lands exactly on EntityErrorBase+2, which the convenience
        overload reserves for dictionary-gap. Entity has no real dictionary-gap code of its own,
        so dictionaryGapCodes is empty and the window code joins reconciliationCodes, same
        treatment already given to Act/Event.                                                   */
    public Task<DimensionResult<EntityControlTotals, EntityRow>> GetEntityAsync(
        int userId, int customerId, DateTime windowStart, DateTime windowEnd, DateTime? asOf = null, CancellationToken cancellationToken = default) =>
        ExecuteAsync<EntityControlTotals, EntityRow>(
            "Entity", "dbo.usp_Insights_Dimension_Entity",
            scopeDeniedCode: EntityErrorBase,
            reconciliationCodes: [EntityErrorBase + 1, EntityErrorBase + 2],
            dictionaryGapCodes: [],
            userId, customerId,
            new { UserID = userId, CustomerID = customerId, WindowStart = windowStart, WindowEnd = windowEnd, AsOf = asOf },
            ReadEntityControlTotalsAsync, cancellationToken);

    /*  [FIX 2026-09-25] Moved off the clean errorBase/+1/+2 convenience overload. Two problems,
        found together: (1) the new window-guard code (51062) lands exactly on RiskErrorBase+2,
        which the convenience overload reserves for dictionary-gap; (2) Risk's TWO real
        dictionary-gap codes (51065, 51066 - "no RiskType mapped" / "no Critical mapped") were
        NEVER actually reachable through the convenience overload at all, since it only ever
        checks errorBase+2 (51062) for that bucket - a pre-existing miscategorization, same class
        as Act's own 51092 bug, fixed here rather than perpetuated now that the file is open.    */
    public Task<DimensionResult<RiskControlTotals, RiskRow>> GetRiskAsync(
        int userId, int customerId, DateTime windowStart, DateTime windowEnd, DateTime? asOf = null, CancellationToken cancellationToken = default) =>
        ExecuteAsync<RiskControlTotals, RiskRow>(
            "Risk", "dbo.usp_Insights_Dimension_Risk",
            scopeDeniedCode: RiskErrorBase,
            reconciliationCodes: [RiskErrorBase + 1, RiskErrorBase + 2],
            dictionaryGapCodes: [RiskErrorBase + 5, RiskErrorBase + 6],
            userId, customerId,
            new { UserID = userId, CustomerID = customerId, WindowStart = windowStart, WindowEnd = windowEnd, AsOf = asOf },
            null, cancellationToken);

    /*  [FIX 2026-09-25] Moved off the clean errorBase/+1/+2 convenience overload. Nature has
        THREE real reconciliation codes (51071, 51072, now +51073 for the window guard) and TWO
        real dictionary-gap codes (51075, 51076) - the convenience overload can express only one
        of each, so 51072 ("per-nature sums plus untagged bucket do not tie", a genuine
        reconciliation failure) was being misclassified as dictionary-gap via errorBase+2, the
        same bug class already found and fixed on Act (51092). Fixed here with the real code
        sets rather than perpetuated.                                                            */
    public Task<DimensionResult<NatureControlTotals, NatureRow>> GetNatureAsync(
        int userId, int customerId, DateTime windowStart, DateTime windowEnd, DateTime? asOf = null, CancellationToken cancellationToken = default) =>
        ExecuteAsync<NatureControlTotals, NatureRow>(
            "Nature", "dbo.usp_Insights_Dimension_Nature",
            scopeDeniedCode: NatureErrorBase,
            reconciliationCodes: [NatureErrorBase + 1, NatureErrorBase + 2, NatureErrorBase + 3],
            dictionaryGapCodes: [NatureErrorBase + 5, NatureErrorBase + 6],
            userId, customerId,
            new { UserID = userId, CustomerID = customerId, WindowStart = windowStart, WindowEnd = windowEnd, AsOf = asOf },
            null, cancellationToken);

    /*  [FIX 2026-09-25] Moved off the clean errorBase/+1/+2 convenience overload - the new
        window-guard code (51082) lands exactly on DepartmentsErrorBase+2, which the convenience
        overload reserves for dictionary-gap. Departments' one real dictionary-gap code (51085)
        moves into dictionaryGapCodes explicitly so it stays reachable.                          */
    public Task<DimensionResult<DepartmentsControlTotals, DepartmentsRow>> GetDepartmentsAsync(
        int userId, int customerId, DateTime windowStart, DateTime windowEnd, DateTime? asOf = null, CancellationToken cancellationToken = default) =>
        ExecuteAsync<DepartmentsControlTotals, DepartmentsRow>(
            "Departments", "dbo.usp_Insights_Dimension_Departments",
            scopeDeniedCode: DepartmentsErrorBase,
            reconciliationCodes: [DepartmentsErrorBase + 1, DepartmentsErrorBase + 2],
            dictionaryGapCodes: [DepartmentsErrorBase + 5],
            userId, customerId,
            new { UserID = userId, CustomerID = customerId, WindowStart = windowStart, WindowEnd = windowEnd, AsOf = asOf },
            null, cancellationToken);

    /*  [FIX 2026-09-25] Moved off the clean errorBase/+1/+2 convenience overload - it maps codes by
        EXACT number, and Act's real THROWs do not fit that shape: 51092 ("sums plus the unlinked
        bucket do not tie") is a genuine RECONCILIATION failure, but the convenience overload
        would classify it as errorBase+2 = dictionary-gap. Pre-existing mismatch, found while
        adding the new window-guard code (51093) below - fixed here rather than perpetuated,
        same treatment Licence/BacklogAging/TimelinessFY already got for the same reason. Act has
        no real dictionary-gap code of its own - EXEC usp_Insights_AssertStatusCoverage covers
        that path, same as every other dimension.                                                */
    public Task<DimensionResult<ActControlTotals, ActRow>> GetActAsync(
        int userId, int customerId, DateTime windowStart, DateTime windowEnd, DateTime? asOf = null, CancellationToken cancellationToken = default) =>
        ExecuteAsync<ActControlTotals, ActRow>(
            "Act", "dbo.usp_Insights_Dimension_Act",
            scopeDeniedCode: ActErrorBase,
            reconciliationCodes: [ActErrorBase + 1, ActErrorBase + 2, ActErrorBase + 3],
            dictionaryGapCodes: [],
            userId, customerId,
            new { UserID = userId, CustomerID = customerId, WindowStart = windowStart, WindowEnd = windowEnd, AsOf = asOf },
            null, cancellationToken);

    /*  [FIX 2026-09-25] Moved off the clean errorBase/+1/+2 convenience overload. Users has
        THREE real reconciliation codes (51101, 51102, 51103 - see sql/12's own reconciliation
        trap note, the distinct-instance-union checks) but the convenience overload only ever
        checks errorBase+1 (51101) for that bucket and errorBase+2 (51102) for dictionary-gap -
        so 51102 ("a user row claims more distinct instances than the union contains") was being
        misclassified as dictionary-gap, and 51103 was not classified at all, falling through to
        the unclassified-SQL-error retry path every time before eventually surfacing as
        DimensionReconciliationException anyway (correct verdict, wrong path, needlessly retried
        four times first). Same bug class as Act's own 51092, fixed here with the real code set.
        The new window-guard code (51104) joins the same reconciliation bucket. Users has no real
        dictionary-gap code of its own.                                                          */
    /*  [FIX 2026-09-25, found live via a rigorous real-data review] UsersHeadcountCalculator has
        existed, unit-tested, since 2026-09-15 (see its own doc comment - built specifically because
        the render prompt asked for a "Reviewer cover {performerUserCount}:{reviewerUserCount}"
        chip with nothing backing it and the model substituted a wrong number). It was never
        actually wired in here. No SQL column backs PerformerUserCount/ReviewerUserCount by design,
        so Dapper's default mapping silently left them at 0 - and a real live tenant-1285 report
        was found stating "0 performer users" / "0 reviewer users" verbatim in its own rendered
        HTML, directly contradicting its own per-user assignment table on the same page (which
        correctly showed several named users with real nonzero PerformerInstances/
        ReviewerInstances). Fixed by post-processing the fetched rows exactly the way the
        calculator's own doc comment always said this should work.                               */
    public async Task<DimensionResult<UsersControlTotals, UsersRow>> GetUsersAsync(
        int userId, int customerId, DateTime windowStart, DateTime windowEnd, DateTime? asOf = null, CancellationToken cancellationToken = default)
    {
        var result = await ExecuteAsync<UsersControlTotals, UsersRow>(
            "Users", "dbo.usp_Insights_Dimension_Users",
            scopeDeniedCode: UsersErrorBase,
            reconciliationCodes: [UsersErrorBase + 1, UsersErrorBase + 2, UsersErrorBase + 3, UsersErrorBase + 4],
            dictionaryGapCodes: [],
            userId, customerId,
            new { UserID = userId, CustomerID = customerId, WindowStart = windowStart, WindowEnd = windowEnd, AsOf = asOf },
            null, cancellationToken);

        var (performerUserCount, reviewerUserCount) = UsersHeadcountCalculator.Compute(result.Rows);
        var correctedControlTotals = result.ControlTotals with
        {
            PerformerUserCount = performerUserCount,
            ReviewerUserCount = reviewerUserCount,
        };

        return new DimensionResult<UsersControlTotals, UsersRow>(
            result.Dimension, correctedControlTotals, result.Rows, result.Detectors,
            result.Assertions, result.Findings, result.DataQuality);
    }

    /*  [FIX 2026-09-25] Moved off the clean errorBase/+1/+2 convenience overload - the new
        window-guard code (51112) lands exactly on InternalErrorBase+2, which the convenience
        overload reserves for dictionary-gap. Internal has no real dictionary-gap code of its
        own. Its existing reconciliation code (51111) is reused for two distinct conditions
        (statutory sums, internal sums) - a separate, pre-existing "one code two conditions" trap
        (CLAUDE.md Sec.5b) left as-is here since fixing it is unrelated to windowing; only the
        window guard is new.                                                                     */
    public Task<DimensionResult<InternalControlTotals, InternalRow>> GetInternalAsync(
        int userId, int customerId, DateTime windowStart, DateTime windowEnd, DateTime? asOf = null, CancellationToken cancellationToken = default) =>
        ExecuteAsync<InternalControlTotals, InternalRow>(
            "Internal", "dbo.usp_Insights_Dimension_Internal",
            scopeDeniedCode: InternalErrorBase,
            reconciliationCodes: [InternalErrorBase + 1, InternalErrorBase + 2],
            dictionaryGapCodes: [],
            userId, customerId,
            new { UserID = userId, CustomerID = customerId, WindowStart = windowStart, WindowEnd = windowEnd, AsOf = asOf },
            null, cancellationToken);

    /*  [FIX 2026-09-25] Moved off the clean errorBase/+1/+2 convenience overload for the same
        reason as Act above: the new window-guard code (51122) collides with what that convention
        implicitly reserved as EventErrorBase+2 = dictionary-gap, even though Event never actually
        threw a real dictionary-gap error before now. Event has no dictionary-gap code of its own
        - EXEC usp_Insights_AssertStatusCoverage covers that path, same as every other dimension. */
    public Task<DimensionResult<EventControlTotals, EventRow>> GetEventAsync(
        int userId, int customerId, DateTime windowStart, DateTime windowEnd, DateTime? asOf = null, int dormancyMonths = 12, CancellationToken cancellationToken = default) =>
        ExecuteAsync<EventControlTotals, EventRow>(
            "Event", "dbo.usp_Insights_Dimension_Event",
            scopeDeniedCode: EventErrorBase,
            reconciliationCodes: [EventErrorBase + 1, EventErrorBase + 2],
            dictionaryGapCodes: [],
            userId, customerId,
            new { UserID = userId, CustomerID = customerId, WindowStart = windowStart, WindowEnd = windowEnd, AsOf = asOf, DormancyMonths = dormancyMonths },
            null, cancellationToken);

    /*  [FIX] Licence's THROWs no longer fit the base/base+1/base+2 single-code-per-kind shape
        every other dimension uses: sql/21 was moved off the 51130 block (collided outright with
        sql/15_freetier_digest_log.sql) onto 51160-51169, AND split its two reused codes into one
        per condition per CLAUDE.md Sec.5b - two reconciliation codes (51161/51162) and two
        dictionary-gap codes (51165/51166), not one of each. The exact-match `errorBase+1`/
        `errorBase+2` overload below cannot express that, so this call goes through the explicit
        overload with the real code sets instead of introducing a false collision between them.  */
    public Task<DimensionResult<LicenceControlTotals, LicenceRow>> GetLicenceAsync(
        int userId, int customerId, DateTime? windowStart = null, DateTime? windowEnd = null, DateTime? asOf = null,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync<LicenceControlTotals, LicenceRow>(
            "Licence", "dbo.usp_Insights_Dimension_Licence",
            scopeDeniedCode: LicenceErrorBase,
            reconciliationCodes: [LicenceErrorBase + 1, LicenceErrorBase + 2, LicenceErrorBase + 3, LicenceErrorBase + 4],
            dictionaryGapCodes: [LicenceErrorBase + 5, LicenceErrorBase + 6, LicenceErrorBase + 7],
            userId, customerId, new { UserID = userId, CustomerID = customerId, AsOf = asOf, WindowStart = windowStart, WindowEnd = windowEnd }, null, cancellationToken);

    /*  [FIX] sql/22-25 all share ONE 51170-51179 block instead of one block each (see sql/22's
        own header note: single-row/fixed-bucket tenant-wide aggregates, not per-member
        dimensions, don't need a full 10-code block on top of each other's) - the clean
        errorBase/+1/+2 convenience overload cannot express 4 procs sharing one block, so all
        four go through the explicit overload with their real, individually-allocated codes,
        same treatment as Licence above. None of the four throw a dictionary-gap code of their
        own - EXEC dbo.usp_Insights_AssertStatusCoverage's own codes (sql/01) cover that path,
        same as every other dimension - so dictionaryGapCodes is empty for all four.            */
    public Task<DimensionResult<BacklogAgingControlTotals, BacklogAgingRow>> GetBacklogAgingAsync(
        int userId, int customerId, DateTime? asOf = null, CancellationToken cancellationToken = default) =>
        ExecuteAsync<BacklogAgingControlTotals, BacklogAgingRow>(
            "BacklogAging", "dbo.usp_Insights_Dimension_BacklogAging",
            scopeDeniedCode: 51170,
            reconciliationCodes: [51171],
            dictionaryGapCodes: [],
            userId, customerId, new { UserID = userId, CustomerID = customerId, AsOf = asOf }, null, cancellationToken);

    public async Task<DimensionResult<TimelinessFYControlTotals, TimelinessFYRow>> GetTimelinessFYAsync(
        int userId, int customerId, DateTime windowStart, DateTime windowEnd, DateTime? asOf = null, CancellationToken cancellationToken = default)
    {
        var result = await ExecuteAsync<TimelinessFYControlTotals, TimelinessFYRow>(
            "TimelinessFY", "dbo.usp_Insights_Dimension_TimelinessFY",
            scopeDeniedCode: 51172,
            reconciliationCodes: [51177],
            dictionaryGapCodes: [],
            userId, customerId,
            new { UserID = userId, CustomerID = customerId, WindowStart = windowStart, WindowEnd = windowEnd, AsOf = asOf },
            null, cancellationToken);
        return ReaderDateLabels.WithReaderPeriods(result, windowStart, windowEnd);
    }

    public async Task<DimensionResult<ForwardPipelineControlTotals, ForwardPipelineRow>> GetForwardPipelineAsync(
        int userId, int customerId, DateTime? asOf = null, CancellationToken cancellationToken = default)
    {
        var result = await ExecuteAsync<ForwardPipelineControlTotals, ForwardPipelineRow>(
            "ForwardPipeline", "dbo.usp_Insights_Dimension_ForwardPipeline",
            scopeDeniedCode: 51173,
            reconciliationCodes: [51174],
            dictionaryGapCodes: [],
            userId, customerId, new { UserID = userId, CustomerID = customerId, AsOf = asOf }, null, cancellationToken);
        return ReaderDateLabels.WithDueDates(result);
    }

    public Task<DimensionResult<EvidenceIntegrityControlTotals, EvidenceIntegrityRow>> GetEvidenceIntegrityAsync(
        int userId, int customerId, DateTime windowStart, DateTime windowEnd, DateTime? asOf = null, CancellationToken cancellationToken = default) =>
        ExecuteAsync<EvidenceIntegrityControlTotals, EvidenceIntegrityRow>(
            "EvidenceIntegrity", "dbo.usp_Insights_Dimension_EvidenceIntegrity",
            scopeDeniedCode: 51175,
            reconciliationCodes: [51176, 51178],
            dictionaryGapCodes: [],
            userId, customerId,
            new { UserID = userId, CustomerID = customerId, WindowStart = windowStart, WindowEnd = windowEnd, AsOf = asOf },
            null, cancellationToken);

    /*  sql/26 owns block 51190-51199: 51190 SCOPE DENIED, 51191 RECONCILIATION FAILED (per-branch
        due counts not tying to the distinct-instance window total). No dictionary-gap code of its
        own - EXEC dbo.usp_Insights_AssertStatusCoverage (sql/01) covers that path, same as every
        other dimension. Deployed and live in production; never modified from this repo.           */
    public Task<DimensionResult<ForwardRiskControlTotals, ForwardRiskRow>> GetForwardRiskAsync(
        int userId, int customerId, DateTime? asOf = null, CancellationToken cancellationToken = default) =>
        ExecuteAsync<ForwardRiskControlTotals, ForwardRiskRow>(
            "ForwardRisk", "dbo.usp_Insights_Dimension_ForwardRisk",
            scopeDeniedCode: 51190,
            reconciliationCodes: [51191],
            dictionaryGapCodes: [],
            userId, customerId, new { UserID = userId, CustomerID = customerId, AsOf = asOf }, null, cancellationToken);

    /*  sql/27 owns block 51200-51209: 51200 SCOPE DENIED, 51201/51202 RECONCILIATION FAILED
        (per-branch gap counts not tying to the gap set; rows not covering every leaf branch). No
        dictionary-gap code of its own - EXEC dbo.usp_Insights_AssertStatusCoverage (sql/01) covers
        that path, same as every other dimension. Deployed and live in production; never modified
        from this repo.                                                                            */
    public Task<DimensionResult<CoverageGapsControlTotals, CoverageGapsRow>> GetCoverageGapsAsync(
        int userId, int customerId, DateTime? asOf = null, CancellationToken cancellationToken = default) =>
        ExecuteAsync<CoverageGapsControlTotals, CoverageGapsRow>(
            "CoverageGaps", "dbo.usp_Insights_Dimension_CoverageGaps",
            scopeDeniedCode: CoverageGapsErrorBase,
            reconciliationCodes: [CoverageGapsErrorBase + 1, CoverageGapsErrorBase + 2],
            dictionaryGapCodes: [],
            userId, customerId, new { UserID = userId, CustomerID = customerId, AsOf = asOf }, null, cancellationToken);

    /// <summary>
    /// Reads the five result sets positionally and translates the proc's THROWs into typed
    /// exceptions. ORDER IS THE CONTRACT - the procs emit no result-set names, so reading these
    /// out of order silently misbinds columns rather than failing.
    ///
    /// Every dimension THROWs BEFORE selecting anything on its failure paths, so there is never a
    /// partial result set to lose here (unlike usp_Insights_GoldenInvariants, which selects
    /// first and then throws - see SqlGoldenRegressionRepository).
    /// </summary>
    private Task<DimensionResult<TControlTotals, TRow>> ExecuteAsync<TControlTotals, TRow>(
        string dimension,
        string procedureName,
        int errorBase,
        int userId,
        int customerId,
        object parameters,
        Func<SqlMapper.GridReader, Task<TControlTotals>>? controlTotalsReader,
        CancellationToken cancellationToken) =>
        ExecuteAsync<TControlTotals, TRow>(
            dimension, procedureName,
            scopeDeniedCode: errorBase,
            reconciliationCodes: [errorBase + 1],
            dictionaryGapCodes: [errorBase + 2],
            userId, customerId, parameters, controlTotalsReader, cancellationToken);

    private async Task<DimensionResult<TControlTotals, TRow>> ExecuteAsync<TControlTotals, TRow>(
        string dimension,
        string procedureName,
        int scopeDeniedCode,
        IReadOnlyCollection<int> reconciliationCodes,
        IReadOnlyCollection<int> dictionaryGapCodes,
        int userId,
        int customerId,
        object parameters,
        Func<SqlMapper.GridReader, Task<TControlTotals>>? controlTotalsReader,
        CancellationToken cancellationToken)
    {
        // [FIX - found live] "Ambiguous column name 'VsPeerStateNormPP'" from
        // usp_Insights_Dimension_Location is genuinely intermittent, not data- or tenant-dependent -
        // confirmed by calling the identical procedure with identical parameters repeatedly:
        // succeeded, succeeded, then failed three times in a row. That pattern rules out a logic
        // bug in the query itself and points to SQL Server occasionally choosing a bad execution
        // plan for this one query. UAT stored procedures cannot be touched right now, so this rides
        // out that transient plan-selection flakiness the same way a transient network blip would be
        // handled - retry a few times with a fresh connection before finally giving up - rather than
        // either failing the whole report or silently excluding a dimension that mostly works fine.
        const int maxAttempts = 4;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                await using var connection = new SqlConnection(connectionString);
                using var multi = await connection.QueryMultipleAsync(
                    new CommandDefinition(
                        procedureName,
                        parameters,
                        commandType: CommandType.StoredProcedure,
                        commandTimeout: DimensionCommandTimeoutSeconds,
                        cancellationToken: cancellationToken));

                /*  [FIX - found live 2026-08-24] Every dimension except Event opens with
                        EXEC dbo.usp_Insights_AssertStatusCoverage;
                    which used to end in a SELECT, adding an extra result set ahead of control_totals
                    that this method skipped explicitly. sql/01's own fix (same pull, "success is
                    silence") made that proc emit NO result set on success - but this skip was not
                    updated to match, so the skip call started consuming control_totals itself, and
                    ReadSingleAsync below ended up reading the ROWS grid instead: "Sequence contains
                    more than one element" for every tenant on every dimension except Event. Confirmed
                    by calling FetchDimensionsActivity directly against real UAT (tenant 23 AND 29 both
                    failed identically) - not tenant-specific, not a Durable Task or SDK issue.
                    The coverage proc emits nothing to skip any more; nothing here should skip it.   */

                var controlTotals = controlTotalsReader is null
                    ? await multi.ReadSingleAsync<TControlTotals>()
                    : await controlTotalsReader(multi);

                var rows = (await multi.ReadAsync<TRow>()).AsList();
                var detectors = (await multi.ReadAsync<DetectorRow>()).Select(ToDetectorPolicy).ToList();
                var assertions = (await multi.ReadAsync<AssertionRow>()).Select(ToAssertion).ToList();
                var findings = (await multi.ReadAsync<FindingRow>()).Select(ToFinding).ToList();
                // [2026-11-03] 'window' note: the proc prints the EXCLUSIVE end date; restate it as
                // the real last day so no LLM step writes "through <day after>" (WindowNoteWording).
                var dataQuality = WindowNoteWording.Normalize(
                    await multi.ReadAsync<DataQualityNote>(),
                    parameters.GetType().GetProperty("WindowEnd")?.GetValue(parameters) as DateTime?);

                var result = new DimensionResult<TControlTotals, TRow>(
                    dimension, controlTotals, rows, detectors, assertions, findings, dataQuality);

                // The two rules no SQL THROW covers. Checked here so they cannot reach a customer.
                result.Validate();

                return result;
            }
            catch (SqlException ex) when (ex.Number == scopeDeniedCode)
            {
                throw new DimensionScopeDeniedException(dimension, userId, customerId, ex);
            }
            catch (SqlException ex) when (reconciliationCodes.Contains(ex.Number))
            {
                throw new DimensionReconciliationException(dimension, customerId, ex);
            }
            catch (SqlException ex) when (dictionaryGapCodes.Contains(ex.Number))
            {
                throw new DimensionDictionaryGapException(dimension, ex);
            }
            catch (SqlException) when (attempt < maxAttempts)
            {
                // Unclassified SQL error (not one of the procedure's own deliberate THROWs) with
                // attempts remaining - swallow and retry on a fresh connection.
            }
            catch (SqlException ex)
            {
                // Same unclassified error, out of retries. FetchDimensionsActivity's own "partial
                // generation" design (design doc Sec.11.4) exists precisely to let one dimension's
                // failure be excluded while every other, unaffected dimension still reaches the
                // customer - this dimension's own numbers genuinely cannot be trusted when its query
                // never ran to completion even after retrying, the same situation
                // DimensionReconciliationException already represents.
                throw new DimensionReconciliationException(dimension, customerId, ex);
            }
        }

        throw new UnreachableException("Loop above always either returns or throws.");
    }

    /*  Entity is the only dimension whose control_totals carry closed vocabularies that do not
        match their C# enum names ('single_entity', 'descend_one_level'), so Dapper's built-in
        string-to-enum mapping cannot do it. Parsed explicitly, fail-closed - the same treatment
        SqlEntityRepository gives the same two values.                                          */
    private static async Task<EntityControlTotals> ReadEntityControlTotalsAsync(SqlMapper.GridReader multi)
    {
        var r = await multi.ReadSingleAsync<EntityControlTotalsRow>();

        return new EntityControlTotals(
            r.ScopedInstances, r.SumOfRows, r.Reconciled, r.OverdueInstances, r.TenantOverduePct,
            r.NodesReported, r.ActiveBranchesInTenant, r.ApexEntityCount,
            ParseShape(r.TenantShape), r.LargestApexInstances, r.LargestApexSharePct,
            ParseGrain(r.ComparisonGrain), r.GrainReason);
    }

    private static DetectorPolicy ToDetectorPolicy(DetectorRow r) =>
        new(r.Detector, r.Eligible, r.Flagged, r.FlaggedPct, ParseEmitMode(r.EmitMode));

    private static Assertion ToAssertion(AssertionRow r) =>
        new(r.AssertionId, r.Metric, r.ScopeLabel, r.Value, r.Rank_, r.OfN,
            r.ComparatorValue, r.VsComparatorPP, ParseDirection(r.Direction), r.Caveat);

    private static Finding ToFinding(FindingRow r) =>
        new(r.FindingId, ParseSeverity(r.Severity), r.Headline, SplitAssertionIds(r.AssertionIds), r.NarrativeGuard);

    /// <summary>
    /// findings.AssertionIds is a comma-separated list of the assertions backing the headline.
    /// Split, never parsed further - an id this wrapper does not recognise is still an id the
    /// prompt layer must be able to resolve.
    /// </summary>
    private static IReadOnlyList<string> SplitAssertionIds(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /*  All four parsers fail closed on an unrecognised value, matching the dictionary's own
        coverage check in sql/01. A vocabulary this wrapper does not know about must never be
        silently treated as any particular meaning - least of all the harmless one.            */

    private static DetectorEmitMode ParseEmitMode(string value) => value switch
    {
        "none" => DetectorEmitMode.None,
        "individual" => DetectorEmitMode.Individual,
        "aggregate" => DetectorEmitMode.Aggregate,
        _ => throw new InvalidOperationException($"Unknown EmitMode '{value}' in detector_policy."),
    };

    private static AssertionDirection? ParseDirection(string? value) => value switch
    {
        null => null,
        "worse" => AssertionDirection.Worse,
        "better" => AssertionDirection.Better,
        _ => throw new InvalidOperationException($"Unknown Direction '{value}' in assertions."),
    };

    private static FindingSeverity ParseSeverity(string value) => value switch
    {
        "info" => FindingSeverity.Info,
        "medium" => FindingSeverity.Medium,
        "high" => FindingSeverity.High,
        _ => throw new InvalidOperationException($"Unknown Severity '{value}' in findings."),
    };

    private static EntityCountShape ParseShape(string value) => value switch
    {
        "single_entity" => EntityCountShape.SingleEntity,
        "multi_entity" => EntityCountShape.MultiEntity,
        _ => throw new InvalidOperationException($"Unknown TenantShape '{value}' from usp_Insights_Dimension_Entity."),
    };

    private static ComparisonGrain ParseGrain(string value) => value switch
    {
        "locations" => ComparisonGrain.Locations,
        "descend_one_level" => ComparisonGrain.DescendOneLevel,
        "apex" => ComparisonGrain.Apex,
        _ => throw new InvalidOperationException($"Unknown ComparisonGrain '{value}' from usp_Insights_Dimension_Entity."),
    };

    /*  [TRAP] init PROPERTIES, NOT POSITIONAL - every SELECT feeding these four carries a
        leading 'xxx' AS ResultSet label column none of them declare. A positional record's
        only constructor requires an exact column match, so Dapper fails outright the moment
        the reader has one column the type does not. An init-property record gets an implicit
        parameterless constructor, so Dapper falls back to set-by-name and ignores ResultSet
        silently. Confirmed via a real run: all 47 DimensionRepositoryTests cases failed with
        this exact cause before the fix (2026-08-20). See DimensionShapes.cs for the same
        treatment applied to every public control_totals/rows type.                          */
    private sealed record DetectorRow
    {
        public string Detector { get; init; } = string.Empty;
        public int Eligible { get; init; }
        public int Flagged { get; init; }
        public decimal FlaggedPct { get; init; }
        public string EmitMode { get; init; } = string.Empty;
    }

    /// <summary>Rank_ carries the trailing underscore the SQL uses - RANK is a reserved word there.</summary>
    private sealed record AssertionRow
    {
        public string AssertionId { get; init; } = string.Empty;
        public string Metric { get; init; } = string.Empty;
        public string ScopeLabel { get; init; } = string.Empty;
        public decimal Value { get; init; }
        public int? Rank_ { get; init; }
        public int? OfN { get; init; }
        public decimal? ComparatorValue { get; init; }
        public decimal? VsComparatorPP { get; init; }
        public string? Direction { get; init; }
        public string? Caveat { get; init; }
    }

    private sealed record FindingRow
    {
        public string FindingId { get; init; } = string.Empty;
        public string Severity { get; init; } = string.Empty;
        public string Headline { get; init; } = string.Empty;
        public string? AssertionIds { get; init; }
        public string? NarrativeGuard { get; init; }
    }

    private sealed record EntityControlTotalsRow
    {
        public int ScopedInstances { get; init; }
        public int SumOfRows { get; init; }
        public bool Reconciled { get; init; }
        public int OverdueInstances { get; init; }
        public decimal TenantOverduePct { get; init; }
        public int NodesReported { get; init; }
        public int ActiveBranchesInTenant { get; init; }
        public int ApexEntityCount { get; init; }
        public string TenantShape { get; init; } = string.Empty;
        public int? LargestApexInstances { get; init; }
        public decimal LargestApexSharePct { get; init; }
        public string ComparisonGrain { get; init; } = string.Empty;
        public string GrainReason { get; init; } = string.Empty;
    }
}


