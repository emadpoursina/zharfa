namespace Zharfa.Api.Purchasing;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Npgsql;
using Zharfa.Api.Data;
using Zharfa.Api.Mabna;
using Zharfa.Api.Mabna.Sync;
using Zharfa.Api.Platform;

/// <summary>The sales metric names of <c>reconcile sales</c> (contracts/cli-and-config.md §1).</summary>
public static class SalesReconcileMetrics
{
    public const string Net = "net";
    public const string Gross = "gross";
    public const string Returns = "returns";
    public const string Discounts = "discounts";
    public const string Vat = "vat";

    /// <summary>Order of the results in the log and the printed line.</summary>
    public static readonly IReadOnlyList<string> All = [Net, Gross, Returns, Discounts, Vat];

    /// <summary>The Overview figure whose availability rule decides the metric (SalesMetricAvailability).</summary>
    public static string FigureOf(string metric) => metric switch
    {
        Net => SalesMetricAvailability.FigureNet,
        Gross => SalesMetricAvailability.FigureGross,
        Returns => SalesMetricAvailability.FigureReturns,
        Discounts => SalesMetricAvailability.FigureDiscounts,
        Vat => SalesMetricAvailability.FigureVat,
        _ => throw new ArgumentOutOfRangeException(nameof(metric)),
    };
}

/// <summary>
/// The developer-run sales reconciliation (FR-019, research R11): compares the system's totals
/// (<c>mabna.fn_sales_totals</c> over the synced copy) with the same totals recomputed from a fresh
/// guarded read of the source for one Jalali month and filter — metric by metric
/// (net, gross, returns, discounts, vat), exact decimal equality, no shared SQL. Writes one
/// <c>reconciliation_run</c> row per metric and, on any mismatch, an <c>audit_log</c> entry
/// <c>reconciliation.mismatch</c>. Unavailable metrics are listed and logged as <c>unavailable</c>
/// and never counted as a pass: with the strict-unavailable flag they block sign-off and keep the
/// exit code non-zero (1); Release 1 commands keep their behavior. No UI.
/// </summary>
public sealed class SalesReconciliation(
    NpgsqlDataSource dataSource,
    IMabnaReader reader,
    ISyncPreflight preflight,
    IOptions<SyncOptions> syncOptions,
    IOptions<SalesOptions> salesOptions,
    DataModeOptions dataMode,
    TimeProvider clock)
{
    public const string AuditActor = "cli:reconcile";
    public const string MismatchAction = "reconciliation.mismatch";

    private const string NoSuccessfulSyncText =
        "هیچ همگام‌سازی موفقی ثبت نشده است؛ مقایسه انجام نشد. No successful sync; reconciliation not run.";

    public async Task<ReconciliationReport> RunAsync(ReconcileCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        ReconciliationReport report;
        try
        {
            report = await ComputeAsync(command, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            report = Failed(command, Scrubbed(command.Basis), SafeMessage(ex));
        }

        try
        {
            await RecordAsync(report, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // The log could not be written. A run whose result is not logged is not a pass.
            return Failed(command, report.Basis, "ثبت نتیجه در پایگاه داده انجام نشد. The reconciliation log could not be written.");
        }

        return report;
    }

    private async Task<ReconciliationReport> ComputeAsync(ReconcileCommand command, CancellationToken cancellationToken)
    {
        var check = await preflight.CheckAsync(probeLogin: true, cancellationToken);
        if (check.Refused)
        {
            return Failed(command, command.Basis, check.RefusalMessage!);
        }

        var map = check.Map!;

        // The sales basis: the configured value when set, else the map's sales-specific value; in
        // production a configured value must equal the verified map value (hard refusal).
        var configured = salesOptions.Value.DiscountBasis;
        var basisError = SalesDiscountBasis.Validate(configured, dataMode.IsProduction, map.SalesDiscountBasis?.Value, map.SalesDiscountBasis?.Status);
        if (basisError is not null)
        {
            return Failed(command, SalesDiscountBasis.Canonical(configured) ?? command.Basis, basisError);
        }

        // Basis precedence (contracts/cli-and-config.md §1): --basis, then the configured
        // Sales__DiscountBasis, then the map's sales-specific value.
        var mapping = new SalesMapping(map, dataMode.IsProduction);
        var basis = SalesDiscountBasis.Canonical(command.Basis)
            ?? SalesDiscountBasis.Canonical(configured)
            ?? SalesDiscountBasis.Canonical(map.SalesDiscountBasis?.Value);

        if (!await HasSucceededSyncAsync(cancellationToken))
        {
            return Failed(command, basis, NoSuccessfulSyncText);
        }

        // Stale marker or per-table signature gaps: the shared evaluation marks only the
        // affected metrics unavailable with resync-required (map reasons win); outcome not pass,
        // exit 1. Overview and reconcile use the same decision function.
        var copyState = await SalesCopyStateReader.ReadAsync(dataSource, cancellationToken);
        var reasons = MetricReasons(
            map, dataMode.IsProduction, basis, copyState.CopyCurrent, command.FilterKind, copyState);

        // The system side is read whenever ANY metric is comparable; the source side needs both
        // headers (every metric depends on them) and reads the two line entities independently.
        var anyComparable = reasons.Any(reason => reason is null);

        var system = anyComparable
            ? await ReadSystemTotalsAsync(command, basis ?? SalesDiscountBasis.Line, cancellationToken)
            : null;

        var source = anyComparable && mapping.SalesInvoice is not null && mapping.SalesReturn is not null
            ? await ReadSourceTotalsAsync(mapping, command, basis, cancellationToken)
            : null;

        var results = new List<MetricComparison>();
        for (var i = 0; i < SalesReconcileMetrics.All.Count; i++)
        {
            var metric = SalesReconcileMetrics.All[i];
            results.Add(ReconciliationComparator.Compare(
                metric,
                system?.Get(metric),
                source?.Get(metric),
                reasons[i]));
        }

        return new ReconciliationReport(
            command.MonthText,
            command.FilterKind,
            command.FilterValue,
            basis,
            dataMode.Mode,
            results,
            ErrorReason: null,
            StrictUnavailable: true);
    }

    /// <summary>
    /// Per-metric availability reasons in <see cref="SalesReconcileMetrics.All"/> order. A product
    /// filter makes VAT unavailable (header tax cannot be split by product); a stale marker or a
    /// per-table signature gap gives resync-required only to the affected metrics through the same
    /// availability evaluation as Overview (map reasons win). Saved signatures are never logged.
    /// </summary>
    internal static IReadOnlyList<string?> MetricReasons(
        SourceMap? map, bool isProduction, string? basis, bool copyCurrent, string? filterKind,
        SalesCopyState? copyState = null)
    {
        var availability = SalesMetricAvailability.Evaluate(
            map, isProduction, hasSucceededSync: true, basis, copyCurrent, copyState);
        var reasons = SalesReconcileMetrics.All
            .Select(metric => availability.TryGetValue(SalesReconcileMetrics.FigureOf(metric), out var reason) ? reason : null)
            .ToList();

        for (var i = 0; i < SalesReconcileMetrics.All.Count; i++)
        {
            if (string.Equals(filterKind, "product", StringComparison.Ordinal) &&
                SalesReconcileMetrics.All[i] == SalesReconcileMetrics.Vat)
            {
                // VAT cannot be derived from header tax under a product filter.
                if (reasons[i] is null)
                {
                    reasons[i] = SalesMetricAvailability.SourceItemUnmapped;
                }

                continue;
            }

            reasons[i] = SalesMetricAvailability.FilterKeyReason(
                map, isProduction, filterKind, reasons[i], copyCurrent, copyState);
        }

        return reasons;
    }

    private ReconciliationReport Failed(ReconcileCommand command, string? basis, string reason) =>
        ReconciliationReport.Failed(command.MonthText, command.FilterKind, command.FilterValue, basis, dataMode.Mode, reason);

    private async Task<bool> HasSucceededSyncAsync(CancellationToken cancellationToken)
    {
        await using var cmd = dataSource.CreateCommand("SELECT EXISTS (SELECT 1 FROM sync_job WHERE status = 'succeeded')");
        var result = await cmd.ExecuteScalarAsync(cancellationToken);
        return result is bool exists && exists;
    }

    /// <summary>The system side: the same function the Overview uses, over the synced copy.</summary>
    private async Task<Totals> ReadSystemTotalsAsync(ReconcileCommand command, string basis, CancellationToken cancellationToken)
    {
        await using var cmd = dataSource.CreateCommand(
            "SELECT gross, returns, net, discounts, vat_invoice, vat_return, vat, with_tax " +
            "FROM mabna.fn_sales_totals(" +
            "@year::smallint, @month::smallint, @pharmacy::text, @product::text, @basis::text)");
        cmd.Parameters.AddWithValue("year", command.Year);
        cmd.Parameters.AddWithValue("month", command.Month);
        cmd.Parameters.AddWithValue("pharmacy", (object?)(command.FilterKind == "pharmacy" ? command.FilterValue : null) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("product", (object?)(command.FilterKind == "product" ? command.FilterValue : null) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("basis", basis);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("fn_sales_totals returned no row.");
        }

        return new Totals(
            Gross: reader.GetDecimal(0),
            Returns: reader.GetDecimal(1),
            Net: reader.GetDecimal(2),
            Discounts: reader.GetDecimal(3),
            VatInvoice: reader.IsDBNull(4) ? null : reader.GetDecimal(4),
            VatReturn: reader.IsDBNull(5) ? null : reader.GetDecimal(5),
            Vat: reader.IsDBNull(6) ? null : reader.GetDecimal(6));
    }

    /// <summary>
    /// The source side: fresh guarded reads of the same objects, with the same keyset paging and map
    /// filters as the sync, mapped by the sync's row mapper, then summed by
    /// <see cref="SalesSourceTotalsCalculator"/>. Shares no SQL with the system side.
    /// </summary>
    private async Task<Totals?> ReadSourceTotalsAsync(SalesMapping mapping, ReconcileCommand command, string? basis, CancellationToken cancellationToken)
    {
        var mapper = new SalesRowMapper(mapping);
        var pager = new KeysetPager(reader, syncOptions.Value.PageSize);
        var maxRejected = syncOptions.Value.MaxRejectedRows;

        var invoices = await ReadHeadersAsync(pager, mapping.SalesInvoice!, mapper.MapInvoice, maxRejected, cancellationToken);
        var returns = await ReadHeadersAsync(pager, mapping.SalesReturn!, mapper.MapReturn, maxRejected, cancellationToken);
        var documents = invoices.Concat(returns).ToList();

        var invoiceKeys = invoices.Select(d => d.SourceKey).ToHashSet(StringComparer.Ordinal);
        var returnKeys = returns.Select(d => d.SourceKey).ToHashSet(StringComparer.Ordinal);

        // Invoice lines come only from salesLine and attach only to invoice headers; return lines
        // come only from salesReturnLine and attach only to return headers. Foreign rows in the
        // shared return-line table are skipped before mapping/reject counting.
        var invoiceLines = mapping.SalesLine is not null
            ? await ReadInvoiceLinesAsync(pager, mapping.SalesLine, mapper, invoiceKeys, maxRejected, cancellationToken)
            : new List<SalesLineRecord>();
        var returnLines = mapping.SalesReturnLine is not null
            ? await ReadReturnLinesAsync(pager, mapping.SalesReturnLine, mapper, returnKeys, maxRejected, cancellationToken)
            : new List<SalesReturnLineRecord>();

        var totals = SalesSourceTotalsCalculator.Compute(
            documents,
            invoiceLines,
            returnLines,
            command.Year,
            command.Month,
            command.FilterKind == "pharmacy" ? command.FilterValue : null,
            command.FilterKind == "product" ? command.FilterValue : null,
            basis ?? SalesDiscountBasis.Line,
            vatMapped: mapping.SalesInvoice!.Tax is not null && mapping.SalesReturn!.Tax is not null);

        return new Totals(totals.Gross, totals.Returns, totals.Net, totals.Discounts, totals.VatInvoice, totals.VatReturn, totals.Vat);
    }

    private static async Task<List<SalesDocumentRecord>> ReadHeadersAsync(
        KeysetPager pager,
        SalesDocumentSource source,
        Func<SourceRow, MappedRow<SalesDocumentRecord>> map,
        int maxRejected,
        CancellationToken cancellationToken)
    {
        var records = new List<SalesDocumentRecord>();
        var rejected = 0;
        await foreach (var page in pager.ReadPagesAsync(
                           new KeysetRequest(source.Object, source.Columns, source.Key, source.Filters),
                           cancellationToken))
        {
            foreach (var row in page)
            {
                var mapped = map(row);
                if (mapped.RejectReason is not null)
                {
                    rejected++;
                    continue;
                }

                records.Add(mapped.Record!);
            }
        }

        if (rejected > maxRejected)
        {
            throw new SyncRowsRejectedException(
                $"{source.Object}: {rejected} rows rejected; limit is {maxRejected}. Sync__MaxRejectedRows.");
        }

        return records;
    }

    private static async Task<List<SalesLineRecord>> ReadInvoiceLinesAsync(
        KeysetPager pager,
        SalesLineSource source,
        SalesRowMapper mapper,
        IReadOnlySet<string> invoiceKeys,
        int maxRejected,
        CancellationToken cancellationToken)
    {
        var records = new List<SalesLineRecord>();
        var rejected = 0;
        await foreach (var page in pager.ReadPagesAsync(
                           new KeysetRequest(source.Object, source.Columns, source.Key, Array.Empty<MabnaFilter>()),
                           cancellationToken))
        {
            foreach (var row in page)
            {
                // Invoice lines attach only to invoice headers; lines of other documents are skipped
                // before mapping, as in the sync.
                var documentKey = PurchaseRowMapper.KeyOf(row, source.DocumentKey);
                if (documentKey is not null && !invoiceKeys.Contains(documentKey))
                {
                    continue;
                }

                var mapped = mapper.MapLine(row);
                if (mapped.RejectReason is not null)
                {
                    rejected++;
                    continue;
                }

                records.Add(mapped.Record!);
            }
        }

        if (rejected > maxRejected)
        {
            throw new SyncRowsRejectedException(
                $"{source.Object}: {rejected} rows rejected; limit is {maxRejected}. Sync__MaxRejectedRows.");
        }

        return records;
    }

    private static async Task<List<SalesReturnLineRecord>> ReadReturnLinesAsync(
        KeysetPager pager,
        SalesReturnLineSource source,
        SalesRowMapper mapper,
        IReadOnlySet<string> returnKeys,
        int maxRejected,
        CancellationToken cancellationToken)
    {
        var records = new List<SalesReturnLineRecord>();
        var rejected = 0;
        await foreach (var page in pager.ReadPagesAsync(
                           new KeysetRequest(source.Object, source.Columns, source.Key, Array.Empty<MabnaFilter>()),
                           cancellationToken))
        {
            foreach (var row in page)
            {
                // Foreign rows of the shared inventory-line table (purchase lines, vendor returns,
                // other operations, invoice-only keys, null keys) are skipped before mapping/reject
                // counting and are never a reject or a Data-quality issue.
                var documentKey = PurchaseRowMapper.KeyOf(row, source.DocumentKey);
                if (documentKey is null || !returnKeys.Contains(documentKey))
                {
                    continue;
                }

                var mapped = mapper.MapReturnLine(row);
                if (mapped.RejectReason is not null)
                {
                    rejected++;
                    continue;
                }

                records.Add(mapped.Record!);
            }
        }

        if (rejected > maxRejected)
        {
            throw new SyncRowsRejectedException(
                $"{source.Object}: {rejected} rows rejected; limit is {maxRejected}. Sync__MaxRejectedRows.");
        }

        return records;
    }

    /// <summary>Writes one reconciliation_run row per metric and one audit entry per mismatch, in one transaction.</summary>
    private async Task RecordAsync(ReconciliationReport report, CancellationToken cancellationToken)
    {
        var runAt = clock.GetUtcNow();
        var results = report.Results.Count > 0
            ? report.Results
            : SalesReconcileMetrics.All.Select(metric => new MetricComparison(metric, null, null, null, ReconcileOutcome.Error)).ToList();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken);

        foreach (var result in results)
        {
            await using var insert = new NpgsqlCommand(
                "INSERT INTO reconciliation_run " +
                "(run_at, jalali_month, filter_kind, filter_value, metric, system_total, source_total, difference, outcome, discount_basis, data_mode) " +
                "VALUES (@run_at, @month, @kind, @value, @metric, @system, @source, @difference, @outcome, @basis, @mode)",
                connection, tx);
            insert.Parameters.AddWithValue("run_at", runAt);
            insert.Parameters.AddWithValue("month", report.Month ?? string.Empty);
            insert.Parameters.AddWithValue("kind", report.FilterKind ?? "none");
            insert.Parameters.AddWithValue("value", (object?)report.FilterValue ?? DBNull.Value);
            insert.Parameters.AddWithValue("metric", result.Metric);
            insert.Parameters.AddWithValue("system", (object?)result.System ?? DBNull.Value);
            insert.Parameters.AddWithValue("source", (object?)result.Source ?? DBNull.Value);
            insert.Parameters.AddWithValue("difference", (object?)result.Difference ?? DBNull.Value);
            insert.Parameters.AddWithValue("outcome", result.Outcome);
            insert.Parameters.AddWithValue("basis", report.Basis ?? SalesDiscountBasis.Line);
            insert.Parameters.AddWithValue("mode", dataMode.Mode);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var mismatch in results.Where(r => r.Outcome == ReconcileOutcome.Mismatch))
        {
            await using var audit = new NpgsqlCommand(
                "INSERT INTO audit_log (at, actor, action, detail) VALUES (@at, @actor, @action, @detail)",
                connection, tx);
            audit.Parameters.AddWithValue("at", runAt.UtcDateTime);
            audit.Parameters.AddWithValue("actor", AuditActor);
            audit.Parameters.AddWithValue("action", MismatchAction);
            audit.Parameters.AddWithValue("detail", PurchasingReconciliation.MismatchAuditDetail(report, mismatch, dataMode));
            await audit.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
    }

    /// <summary>Admin-safe text for a failed run: no hosts, logins or real object names.</summary>
    private static string SafeMessage(Exception ex) => ex switch
    {
        MabnaSourceUnavailableException => RedactionHelper.Scrub(ex.Message),
        MabnaAccessDeniedException => "دسترسی به منبع مجاز نیست. Source access refused.",
        SyncRowsRejectedException => RedactionHelper.Scrub(ex.Message),
        NpgsqlException or Npgsql.PostgresException =>
            "خطای پایگاه داده در مقایسه. Database error during reconciliation.",
        _ => $"خطای داخلی در مقایسه ({ex.GetType().Name}). Internal reconciliation error.",
    };

    private static string? Scrubbed(string? basis) => basis;

    private sealed record Totals(
        decimal? Gross,
        decimal? Returns,
        decimal? Net,
        decimal? Discounts,
        decimal? VatInvoice,
        decimal? VatReturn,
        decimal? Vat)
    {
        public decimal? Get(string metric) => metric switch
        {
            SalesReconcileMetrics.Net => Net,
            SalesReconcileMetrics.Gross => Gross,
            SalesReconcileMetrics.Returns => Returns,
            SalesReconcileMetrics.Discounts => Discounts,
            SalesReconcileMetrics.Vat => Vat,
            _ => null,
        };
    }
}
