namespace Zharfa.Api.Mabna.Sync;

using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Zharfa.Api.Data;
using Zharfa.Api.Mabna;

/// <summary>
/// Runs one purchasing sync inside a single PostgreSQL transaction (FR-010, SC-003): masters,
/// headers and lines are read through the connector (keyset pages), mapped, and written to the
/// <c>mabna</c> schema together with the per-table watermarks in <c>source_record</c>. Any failure
/// rolls the whole run back, so the previous data and watermarks stay as they were.
///
/// Order: vendor → product → invoice → return → lines. Header tables (invoice, return) are read in
/// full (idWatermark) or through their change marker plus a key-only pass (rowversion, modifiedAt),
/// so a header that is deleted or cancelled at the source reaches the copy on the next run; its lines
/// go with it (ON DELETE CASCADE). Lines are always read in full and replaced as a set: a stored line
/// is kept only when the full read still returns it. Lines whose document is not a synced purchase
/// document are skipped (they belong to other source documents).
///
/// Rejected rows (unparseable date, missing key, negative amount…) are not stored. More than
/// <see cref="SyncRunRequest.MaxRejectedRows"/> in one table fails the run.
/// </summary>
public sealed class SyncRunner(NpgsqlDataSource dataSource, IMabnaReader reader) : ISyncRunWorker
{
    public async Task<SyncRunResult> RunAsync(SyncRunRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var completed = new List<SyncTableCounts>();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var tx = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            var mapping = new PurchaseMapping(request.Map, request.IsProduction);
            var mapper = new PurchaseRowMapper(mapping);
            var pager = new KeysetPager(reader, request.PageSize);

            await using (var stage = Cmd(connection, tx, StageTablesSql))
            {
                await stage.ExecuteNonQueryAsync(cancellationToken);
            }

            var states = await LoadStatesAsync(connection, tx, cancellationToken);
            var run = new RunState(connection, tx, request, mapping, mapper, pager, states);

            completed.Add(await SyncMastersAsync(run, LogicalTables.Vendor, mapping.Vendor, MasterKind.Vendor, cancellationToken));
            AfterTable(request, completed);

            completed.Add(await SyncMastersAsync(run, LogicalTables.Product, mapping.Product, MasterKind.Product, cancellationToken));
            AfterTable(request, completed);

            // Phase 2, optional: the drug group master is synced only when its object is mapped and usable.
            if (mapping.ProductCategory is { } categorySource)
            {
                completed.Add(await SyncMastersAsync(run, LogicalTables.ProductCategory, categorySource, MasterKind.ProductCategory, cancellationToken));
                AfterTable(request, completed);
            }

            completed.Add(await SyncDocumentsAsync(run, LogicalTables.Invoice, mapping.Invoice, "invoice", cancellationToken));
            AfterTable(request, completed);

            completed.Add(await SyncDocumentsAsync(run, LogicalTables.Return, mapping.Return, "return", cancellationToken));
            AfterTable(request, completed);

            completed.Add(await SyncLinesAsync(run, cancellationToken));
            AfterTable(request, completed);

            // Phase 6 (research R6): mapped vendor-financial entities sync in the SAME transaction, watermarks,
            // reject budget and "failure keeps last good copy" rule. Unmapped entities are skipped (a
            // purchasing-only install stays complete); a mapped entity that fails fails the whole run.
            var financialMapping = new VendorFinancialMapping(request.Map, request.IsProduction);
            var financialMapper = new VendorFinancialRowMapper(financialMapping);
            foreach (var (table, source) in financialMapping.Sources)
            {
                completed.Add(await SyncFinancialAsync(run, table, source, financialMapper, cancellationToken));
                AfterTable(request, completed);
            }

            // Phase 8 (spec 010, research R4): the seven optional Release 2 tables in the same single
            // transaction, after Release 1 — masters, documents, then dependent rows. Entities absent
            // from the map (or unusable in this data mode) are skipped, so a Release 1-only map syncs
            // unchanged; a mapped sales entity that fails fails the whole run like any other table.
            var salesMapping = new SalesMapping(request.Map, request.IsProduction);
            var salesMapper = new SalesRowMapper(salesMapping);
            // Every sales block below needs the mapper, so it is set before them, unconditionally:
            // a map without pharmacy (absent or candidate) only skips the pharmacy table and makes
            // pharmacy-dependent figures unavailable — it must not null-crash the remaining
            // sales blocks (which would roll back the whole sync, Release 1 included).
            run.SalesMapping = salesMapping;
            run.SalesMapper = salesMapper;
            var storedCopyFormat = await ReadSalesCopyFormatAsync(connection, tx, cancellationToken);
            var storedSignatures = await ReadSalesSignaturesAsync(connection, tx, cancellationToken);
            var copyState = new SalesCopyState(
                CopyCurrent: !RequiresFullSalesRead(storedCopyFormat),
                SavedSignatures: storedSignatures);
            run.ForceFullSales = RequiresFullSalesRead(storedCopyFormat, salesMapping, copyState);
            if (salesMapping.Pharmacy is { } pharmacySource)
            {
                completed.Add(await SyncSalesMastersAsync(run, LogicalTables.Pharmacy, pharmacySource, SalesMasterKind.Pharmacy, cancellationToken));
                AfterTable(request, completed);
            }

            if (salesMapping.SalesRepresentative is { } representativeSource)
            {
                completed.Add(await SyncSalesMastersAsync(run, LogicalTables.SalesRepresentative, representativeSource, SalesMasterKind.Representative, cancellationToken));
                AfterTable(request, completed);
            }

            if (salesMapping.SalesInvoice is { } invoiceSource)
            {
                completed.Add(await SyncSalesDocumentsAsync(run, LogicalTables.SalesInvoice, invoiceSource, SalesMapping.InvoiceDocType, cancellationToken));
                AfterTable(request, completed);
            }

            if (salesMapping.SalesReturn is { } returnSource)
            {
                completed.Add(await SyncSalesDocumentsAsync(run, LogicalTables.SalesReturn, returnSource, SalesMapping.ReturnType, cancellationToken));
                AfterTable(request, completed);
            }

            if (salesMapping.ReceivableDocument is { } receivableSource)
            {
                completed.Add(await SyncReceivableDocumentsAsync(run, LogicalTables.ReceivableDocument, receivableSource, cancellationToken));
                AfterTable(request, completed);
            }

            if (salesMapping.SalesLine is { } lineSource)
            {
                completed.Add(await SyncSalesLinesAsync(run, LogicalTables.SalesLine, lineSource, cancellationToken));
                AfterTable(request, completed);
            }

            if (salesMapping.SalesReturnLine is { } returnLineSource)
            {
                completed.Add(await SyncSalesReturnLinesAsync(run, LogicalTables.SalesReturnLine, returnLineSource, cancellationToken));
                AfterTable(request, completed);
            }

            if (salesMapping.ReceivableCheque is { } chequeSource)
            {
                completed.Add(await SyncReceivableChequesAsync(run, LogicalTables.ReceivableCheque, chequeSource, cancellationToken));
                AfterTable(request, completed);
            }

            // Every successful sync writes the resulting per-table signature map in the same
            // transaction (including when no table was fully read): a table not in the current
            // mapping loses its saved signature, an incrementally read mapped table keeps it, and
            // a fully-read mapped table gets the current one. A map with no sales entity simply
            // writes an empty map without affecting Release 1 tables or the format marker.
            var updatedSignatures = SalesCopySignatures.UpdateAfterFullReads(
                storedSignatures, salesMapping, run.FullSalesReadTables);
            await WriteSalesSignaturesAsync(connection, tx, updatedSignatures, cancellationToken);

            if (CanMarkSalesCopyCurrent(salesMapping, run.StateOf))
            {
                await MarkSalesCopyFormatCurrentAsync(connection, tx, cancellationToken);
            }

            await RelinkAsync(connection, tx, cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return new SyncRunResult(completed);
        }
        catch (Exception ex)
        {
            try
            {
                await tx.RollbackAsync(CancellationToken.None);
            }
            catch (Exception)
            {
                // The transaction is already unusable; the failure below is what the Admin needs.
            }

            throw new SyncRunException(SafeErrorMessage(ex), completed, ex);
        }
    }

    /// <summary>
    /// Admin-visible text for a failed run. Connector messages are already free of hosts and logins;
    /// object names and database details are never copied from other exceptions.
    /// </summary>
    public static string SafeErrorMessage(Exception ex) => ex switch
    {
        SyncRunException => RedactionHelper.Scrub(ex.Message),
        SyncRowsRejectedException => RedactionHelper.Scrub(ex.Message),
        SyncFaultInjectedException => RedactionHelper.Scrub(ex.Message),
        MabnaSourceUnavailableException => RedactionHelper.Scrub(ex.Message),
        MabnaAccessDeniedException => "دسترسی به منبع مجاز نیست. Source access refused.",
        Zharfa.Api.Backups.BackupFailedException =>
            "پشتیبان‌گیری پیش از همگام‌سازی ناموفق بود؛ همگام‌سازی انجام نشد و داده‌ها دست‌نخورده ماند. " +
            RedactionHelper.Scrub(ex.Message),
        OperationCanceledException => "همگام‌سازی لغو شد. Sync was cancelled.",
        Npgsql.NpgsqlException or Npgsql.PostgresException =>
            $"خطای پایگاه داده در همگام‌سازی ({ex.GetType().Name}). Database error during sync.",
        _ => $"خطای داخلی در همگام‌سازی ({ex.GetType().Name}). Internal sync error.",
    };

    private static void AfterTable(SyncRunRequest request, List<SyncTableCounts> completed)
    {
        if (request.FailAfterTables is { } after && completed.Count >= after)
        {
            throw new SyncFaultInjectedException(
                "خطای تزریق‌شده برای آزمون توسعه. Injected development fault after the configured table count.");
        }
    }

    // ---------------------------------------------------------------- masters

    private enum MasterKind
    {
        Vendor,
        Product,
        ProductCategory,
    }

    private async Task<SyncTableCounts> SyncMastersAsync(
        RunState run,
        string table,
        MasterSource source,
        MasterKind kind,
        CancellationToken cancellationToken)
    {
        // Masters are read in full on every run with a key diff, whatever change marker the map gives
        // them (research R5): the marker is ignored, so no watermark is kept and no key pass is needed.
        var state = run.StateOf(table);
        var plan = IncrementalPlanner.PlanTable(source.Key, source.Change, state, run.IsFullRun, isDocument: false);
        var counters = new TableCounters(table);

        await foreach (var page in run.Pager.ReadPagesAsync(
                           new KeysetRequest(source.Object, source.Columns, plan.PageColumn, WithChangePredicate(source.Filters, plan)),
                           cancellationToken))
        {
            var batch = new Dictionary<string, MasterRecord>(StringComparer.Ordinal);
            foreach (var row in page)
            {
                counters.Read++;
                var mapped = kind switch
                {
                    MasterKind.Vendor => run.Mapper.MapVendor(row),
                    MasterKind.Product => run.Mapper.MapProduct(row),
                    _ => run.Mapper.MapProductCategory(row),
                };
                if (mapped.RejectReason is not null)
                {
                    counters.Reject(mapped.RejectReason, PurchaseRowMapper.KeyOf(row, source.KeyColumns));
                    continue;
                }

                batch[mapped.Record!.SourceKey] = mapped.Record;
            }

            if (batch.Count == 0)
            {
                continue;
            }

            var (inserted, updated) = await UpsertMastersAsync(run, kind, batch.Values.ToList(), cancellationToken);
            counters.Inserted += inserted;
            counters.Updated += updated;
            var stageSql = kind switch
            {
                MasterKind.Vendor => StageVendorSql,
                MasterKind.Product => StageProductSql,
                _ => StageCategorySql,
            };
            await StageKeysAsync(run, stageSql, batch.Keys.ToArray(), cancellationToken);
        }

        counters.EnsureWithinRejectLimit(run.Request.MaxRejectedRows);

        if (plan.DeleteScope == DeleteScope.AllUnseen)
        {
            counters.Deleted = await DeleteUnseenMastersAsync(run, kind, cancellationToken);
        }

        await SaveStateAsync(run, table, new ChangeMarker(ChangeStrategy.Full, null), null, fullRead: true, state, cancellationToken);
        return counters.ToCounts();
    }

    private static async Task<(int Inserted, int Updated)> UpsertMastersAsync(
        RunState run,
        MasterKind kind,
        IReadOnlyList<MasterRecord> records,
        CancellationToken cancellationToken)
    {
        var keys = records.Select(r => r.SourceKey).ToArray();
        var names = records.Select(r => r.NameFa).ToArray();

        NpgsqlCommand cmd;
        switch (kind)
        {
            case MasterKind.Vendor:
                cmd = Cmd(run.Connection, run.Tx, UpsertVendorSql);
                cmd.Parameters.AddWithValue("keys", keys);
                cmd.Parameters.AddWithValue("names", names);
                cmd.Parameters.AddWithValue("actives", records.Select(r => r.IsActiveSource is null ? null : (r.IsActiveSource.Value ? "true" : "false")).ToArray());
                cmd.Parameters.AddWithValue("codes", records.Select(r => r.Code).ToArray());
                break;
            case MasterKind.Product:
                cmd = Cmd(run.Connection, run.Tx, UpsertProductSql);
                cmd.Parameters.AddWithValue("keys", keys);
                cmd.Parameters.AddWithValue("names", names);
                cmd.Parameters.AddWithValue("groups", records.Select(r => r.CategoryKey).ToArray());
                break;
            default:
                cmd = Cmd(run.Connection, run.Tx, UpsertCategorySql);
                cmd.Parameters.AddWithValue("keys", keys);
                cmd.Parameters.AddWithValue("names", names);
                break;
        }

        cmd.Parameters.AddWithValue("synced_at", run.Request.StartedAt);
        await using (cmd)
        {
            return await ReadCountsAsync(cmd, cancellationToken);
        }
    }

    private static async Task<int> DeleteUnseenMastersAsync(RunState run, MasterKind kind, CancellationToken cancellationToken)
    {
        if (kind == MasterKind.Vendor)
        {
            await using var detach = Cmd(run.Connection, run.Tx, DetachVendorSql);
            await detach.ExecuteNonQueryAsync(cancellationToken);

            // The payables tables hold the same vendor_id FK (0011, no ON DELETE action), so a vendor
            // that leaves the source must detach them too — otherwise the delete below fails and rolls
            // back the single sync transaction, wedging every later "Sync now". Run even when no
            // financial entity is mapped: rows may remain from an earlier mapped sync. The rows keep
            // vendor_source_key, which the financial figures filter on and RelinkAsync restores from.
            await using var detachPayableDocuments = Cmd(run.Connection, run.Tx, DetachVendorPayableDocumentsSql);
            await detachPayableDocuments.ExecuteNonQueryAsync(cancellationToken);
            await using var detachPayableCheques = Cmd(run.Connection, run.Tx, DetachVendorPayableChequesSql);
            await detachPayableCheques.ExecuteNonQueryAsync(cancellationToken);
            await using var detachPayments = Cmd(run.Connection, run.Tx, DetachVendorPaymentsSql);
            await detachPayments.ExecuteNonQueryAsync(cancellationToken);

            await using var delete = Cmd(run.Connection, run.Tx, DeleteVendorSql);
            return Convert.ToInt32(await delete.ExecuteScalarAsync(cancellationToken));
        }

        if (kind == MasterKind.ProductCategory)
        {
            // Product rows keep their drug_group_key text; a deleted category falls into the unknown bucket.
            await using var deleteCategory = Cmd(run.Connection, run.Tx, DeleteCategorySql);
            return Convert.ToInt32(await deleteCategory.ExecuteScalarAsync(cancellationToken));
        }

        await using var detachProduct = Cmd(run.Connection, run.Tx, DetachProductSql);
        await detachProduct.ExecuteNonQueryAsync(cancellationToken);

        // Phase 8 (pr-review C1, FR-008/FR-025): a synced sales line holds the same product_id FK
        // (0012, no ON DELETE action), so a product that leaves the source must detach them too —
        // otherwise the delete below fails on sales_line_product_id_fkey and rolls back the single
        // sync transaction, wedging every later "Sync now" for Release 1 and Release 2 alike. The
        // line keeps its product_source_key: RelinkAsync restores product_id when the key maps to a
        // live product again, and a NULL product otherwise counts under «نامشخص»
        // (sales-line-unknown-product) instead of failing the run.
        await using var detachSalesLines = Cmd(run.Connection, run.Tx, DetachSalesLineProductSql);
        await detachSalesLines.ExecuteNonQueryAsync(cancellationToken);
        await using var detachSalesReturnLines = Cmd(run.Connection, run.Tx, DetachSalesReturnLineProductSql);
        await detachSalesReturnLines.ExecuteNonQueryAsync(cancellationToken);
        await using var deleteProduct = Cmd(run.Connection, run.Tx, DeleteProductSql);
        return Convert.ToInt32(await deleteProduct.ExecuteScalarAsync(cancellationToken));
    }

    // ---------------------------------------------------------------- headers

    private async Task<SyncTableCounts> SyncDocumentsAsync(
        RunState run,
        string table,
        DocumentSource source,
        string docType,
        CancellationToken cancellationToken)
    {
        var state = run.StateOf(table);

        // Header tables are read in full (idWatermark) or by change marker plus a key-only pass
        // (rowversion, modifiedAt), so that deletions and cancellations reach the copy on every run.
        var plan = IncrementalPlanner.PlanTable(source.Key, source.Change, state, run.IsFullRun, isDocument: true);
        var tracker = new ChangeTracker(source.Change, source.KeyColumns[0], state.Watermark);
        var counters = new TableCounters(table);

        // Keys of rows that were read but cannot be stored. A full load would not store them, so an
        // incremental run must drop any older copy of such a row (see the rejected-key delete below).
        var rejectedKeys = new List<string>();

        await foreach (var page in run.Pager.ReadPagesAsync(
                           new KeysetRequest(source.Object, source.Columns, plan.PageColumn, WithChangePredicate(source.Filters, plan)),
                           cancellationToken))
        {
            var batch = new Dictionary<string, DocumentRecord>(StringComparer.Ordinal);
            foreach (var row in page)
            {
                counters.Read++;
                var keyText = PurchaseRowMapper.KeyOf(row, source.KeyColumns);
                if (!tracker.Observe(row))
                {
                    counters.Reject("change-marker-invalid", keyText);
                    AddRejectedKey(rejectedKeys, keyText);
                    continue;
                }

                var mapped = docType == "invoice" ? run.Mapper.MapInvoice(row) : run.Mapper.MapReturn(row);
                if (mapped.RejectReason is not null)
                {
                    counters.Reject(mapped.RejectReason, keyText);
                    AddRejectedKey(rejectedKeys, keyText);
                    continue;
                }

                if (mapped.Warning is not null)
                {
                    counters.Warnings++;
                }

                batch[mapped.Record!.SourceKey] = mapped.Record;
            }

            if (batch.Count == 0)
            {
                continue;
            }

            var (inserted, updated) = await UpsertDocumentsAsync(run, batch.Values.ToList(), cancellationToken);
            counters.Inserted += inserted;
            counters.Updated += updated;
            await StageDocumentsAsync(run, docType, batch.Keys.ToArray(), cancellationToken);
        }

        if (plan.KeyPass)
        {
            // Stage every source key, not only the changed rows, so the deletes below see the whole source.
            await StageAllDocumentKeysAsync(run, source, docType, cancellationToken);
        }

        counters.EnsureWithinRejectLimit(run.Request.MaxRejectedRows);

        if (plan.KeyPass && rejectedKeys.Count > 0)
        {
            // The key-only pass staged these keys, so the delete below would keep their stale copies.
            var (documents, lines) = await DeleteRejectedDocumentsAsync(run, docType, rejectedKeys, cancellationToken);
            counters.Deleted += documents;
            run.CascadedLineDeletes += lines;
        }

        if (plan.DeleteScope == DeleteScope.AllUnseen)
        {
            var (documents, lines) = await DeleteUnseenDocumentsAsync(run, docType, cancellationToken);
            counters.Deleted += documents;
            run.CascadedLineDeletes += lines;
        }

        await SaveStateAsync(run, table, source.Change, tracker.Watermark, plan.FullRead, state, cancellationToken);
        return counters.ToCounts();
    }

    private static void AddRejectedKey(List<string> rejectedKeys, string? keyText)
    {
        if (keyText is not null)
        {
            rejectedKeys.Add(keyText);
        }
    }

    /// <summary>Key-only read of the whole source object (same filters, no change predicate), staged for deletes.</summary>
    private static async Task StageAllDocumentKeysAsync(
        RunState run,
        DocumentSource source,
        string docType,
        CancellationToken cancellationToken)
    {
        await foreach (var page in run.Pager.ReadPagesAsync(
                           new KeysetRequest(source.Object, source.KeyColumns, source.Key, source.Filters),
                           cancellationToken))
        {
            var keys = page
                .Select(row => PurchaseRowMapper.KeyOf(row, source.KeyColumns))
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (keys.Length > 0)
            {
                await StageDocumentsAsync(run, docType, keys, cancellationToken);
            }
        }
    }

    private static async Task<(int Inserted, int Updated)> UpsertDocumentsAsync(
        RunState run,
        IReadOnlyList<DocumentRecord> records,
        CancellationToken cancellationToken)
    {
        var cmd = Cmd(run.Connection, run.Tx, UpsertDocumentSql);
        cmd.Parameters.AddWithValue("keys", records.Select(r => r.SourceKey).ToArray());
        cmd.Parameters.AddWithValue("types", records.Select(r => r.DocType).ToArray());
        cmd.Parameters.AddWithValue("numbers", records.Select(r => r.DocNumber).ToArray());
        cmd.Parameters.AddWithValue("vendors", records.Select(r => r.VendorSourceKey).ToArray());
        cmd.Parameters.AddWithValue("dates", records.Select(r => r.DocDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("jys", records.Select(r => r.JalaliYear.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("jms", records.Select(r => r.JalaliMonth.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("jds", records.Select(r => r.JalaliDay.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("cancelled", records.Select(r => r.Cancelled ? "true" : "false").ToArray());
        cmd.Parameters.AddWithValue("discounts", records.Select(r => r.DocDiscount.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("synced_at", run.Request.StartedAt);
        await using (cmd)
        {
            return await ReadCountsAsync(cmd, cancellationToken);
        }
    }

    /// <summary>
    /// Deletes local documents of one type whose key was not staged by this run. Callers run it only
    /// after a complete key set was staged (a full read or the key-only pass). Returns the document
    /// count and the purchase lines removed with them by ON DELETE CASCADE (sync_log, T106).
    /// </summary>
    private static async Task<(int Documents, int Lines)> DeleteUnseenDocumentsAsync(RunState run, string docType, CancellationToken cancellationToken)
    {
        await using var cmd = Cmd(run.Connection, run.Tx, DeleteUnseenDocumentsSql);
        cmd.Parameters.AddWithValue("doc_type", docType);
        return await ReadDeleteCountsAsync(cmd, cancellationToken);
    }

    /// <summary>
    /// Deletes the local copies of changed rows that cannot be stored (see <c>SyncDocumentsAsync</c>).
    /// Returns the document count and the cascaded line count.
    /// </summary>
    private static async Task<(int Documents, int Lines)> DeleteRejectedDocumentsAsync(
        RunState run,
        string docType,
        IReadOnlyList<string> keys,
        CancellationToken cancellationToken)
    {
        await using var cmd = Cmd(run.Connection, run.Tx, DeleteRejectedDocumentsSql);
        cmd.Parameters.AddWithValue("doc_type", docType);
        cmd.Parameters.AddWithValue("keys", keys.Distinct(StringComparer.Ordinal).ToArray());
        return await ReadDeleteCountsAsync(cmd, cancellationToken);
    }

    /// <summary>Reads the (documents, cascaded lines) pair of a header delete statement.</summary>
    private static async Task<(int Documents, int Lines)> ReadDeleteCountsAsync(NpgsqlCommand cmd, CancellationToken cancellationToken)
    {
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return (0, 0);
        }

        return (checked((int)reader.GetInt64(0)), checked((int)reader.GetInt64(1)));
    }

    // ---------------------------------------------------------------- sales copy format (spec 011)

    internal const int CurrentSalesCopyFormat = 2;

    private const string ReadSalesCopyFormatSql =
        "SELECT format FROM mabna.sales_copy_format WHERE id = 1";

    private const string MarkSalesCopyFormatSql = """
        INSERT INTO mabna.sales_copy_format (id, format) VALUES (1, @format::smallint)
        ON CONFLICT (id) DO UPDATE SET format = EXCLUDED.format
        """;

    private const string ReadSalesSignaturesSql =
        "SELECT signatures::text FROM mabna.sales_copy_format WHERE id = 1";

    private const string WriteSalesSignaturesSql = """
        INSERT INTO mabna.sales_copy_format (id, format, signatures)
        VALUES (1, 1, @signatures::jsonb)
        ON CONFLICT (id) DO UPDATE SET signatures = EXCLUDED.signatures
        """;

    /// <summary>A missing marker or an older format forces a full read of every mapped sales entity.</summary>
    internal static bool RequiresFullSalesRead(int? storedFormat) =>
        storedFormat is null || storedFormat.Value < CurrentSalesCopyFormat;

    /// <summary>
    /// True when the next sync must read every mapped sales entity in full (spec 011 T049): the
    /// format marker is stale, or a sales entity that is actually mapped/read in this run has a
    /// current usable-item/filter/rule/column signature differing from its saved value (a missing
    /// saved value counts as never read). An entity that is not mapped (or not usable in this
    /// data mode) is not in the current signature map and never forces a read.
    /// </summary>
    internal static bool RequiresFullSalesRead(int? storedFormat, SalesMapping mapping, SalesCopyState copy)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(copy);
        if (RequiresFullSalesRead(storedFormat) || !copy.CopyCurrent)
        {
            return true;
        }

        // Pure-test default: no signature comparison (assume the copy matches the map).
        if (copy.SavedSignatures is null)
        {
            return false;
        }

        var saved = SalesCopySignatures.CanonicalizeSignatures(copy.SavedSignatures);
        var current = SalesCopySignatures.Build(mapping);
        foreach (var (table, signature) in current)
        {
            if (!saved.TryGetValue(table, out var savedSignature))
            {
                return true; // never fully read with this signature
            }

            if (!SalesCopySignatures.Equal(signature, savedSignature))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>At least one mapped sales entity will be read in this run (marker advance is allowed).</summary>
    internal static bool HasMappedSalesEntities(SalesMapping mapping) =>
        mapping.Pharmacy is not null || mapping.SalesRepresentative is not null ||
        mapping.SalesInvoice is not null || mapping.SalesReturn is not null ||
        mapping.SalesLine is not null || mapping.SalesReturnLine is not null;

    /// <summary>
    /// The copy format marker may advance only after every sales entity the map currently maps has
    /// a full load recorded (spec 011 T042) — not merely because one mapped entity was read. An
    /// entity the map does not map (or cannot use in this mode) is not required.
    /// </summary>
    internal static bool CanMarkSalesCopyCurrent(SalesMapping mapping, Func<string, TableSyncState> stateOf)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(stateOf);
        return HasMappedSalesEntities(mapping)
            && (!HasEntity(mapping.Pharmacy) || Loaded(LogicalTables.Pharmacy))
            && (!HasEntity(mapping.SalesRepresentative) || Loaded(LogicalTables.SalesRepresentative))
            && (!HasEntity(mapping.SalesInvoice) || Loaded(LogicalTables.SalesInvoice))
            && (!HasEntity(mapping.SalesReturn) || Loaded(LogicalTables.SalesReturn))
            && (!HasEntity(mapping.SalesLine) || Loaded(LogicalTables.SalesLine))
            && (!HasEntity(mapping.SalesReturnLine) || Loaded(LogicalTables.SalesReturnLine));

        static bool HasEntity(object? entity) => entity is not null;
        bool Loaded(string table) => stateOf(table).LastFullLoadAt is not null;
    }

    private static async Task<int?> ReadSalesCopyFormatAsync(NpgsqlConnection connection, NpgsqlTransaction tx, CancellationToken cancellationToken)
    {
        await using var cmd = Cmd(connection, tx, ReadSalesCopyFormatSql);
        var value = await cmd.ExecuteScalarAsync(cancellationToken);
        if (value is null or DBNull)
        {
            return null;
        }

        return Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    private static async Task<IReadOnlyDictionary<string, string>> ReadSalesSignaturesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction tx,
        CancellationToken cancellationToken)
    {
        await using var cmd = Cmd(connection, tx, ReadSalesSignaturesSql);
        var value = await cmd.ExecuteScalarAsync(cancellationToken);
        if (value is null or DBNull)
        {
            return new SortedDictionary<string, string>(StringComparer.Ordinal);
        }

        return SalesCopySignatures.ParseSaved(Convert.ToString(value, CultureInfo.InvariantCulture));
    }

    private static async Task MarkSalesCopyFormatCurrentAsync(NpgsqlConnection connection, NpgsqlTransaction tx, CancellationToken cancellationToken)
    {
        await using var cmd = Cmd(connection, tx, MarkSalesCopyFormatSql);
        cmd.Parameters.AddWithValue("format", CurrentSalesCopyFormat);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task WriteSalesSignaturesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction tx,
        IReadOnlyDictionary<string, string> signatures,
        CancellationToken cancellationToken)
    {
        await using var cmd = Cmd(connection, tx, WriteSalesSignaturesSql);
        cmd.Parameters.AddWithValue("signatures", SalesCopySignatures.SerializeForStorage(signatures));
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    // ---------------------------------------------------------------- lines

    // ---------------------------------------------------------------- sales (Phase 8, spec 010)

    private enum SalesMasterKind
    {
        Pharmacy,
        Representative,
    }

    /// <summary>
    /// Pharmacy / sales representative masters: read in full on every run with a key diff, whatever
    /// change marker the map gives them (the Release 1 masters' rule, research R5). A deleted master
    /// detaches its referencing rows first (they keep the source key and land in the unknown bucket).
    /// </summary>
    private async Task<SyncTableCounts> SyncSalesMastersAsync(
        RunState run,
        string table,
        SalesMasterSource source,
        SalesMasterKind kind,
        CancellationToken cancellationToken)
    {
        var state = run.StateOf(table);
        var plan = IncrementalPlanner.PlanTable(source.Key, source.Change, state, run.IsFullRun || run.ForceFullSales, isDocument: false);
        if (plan.FullRead)
        {
            run.FullSalesReadTables.Add(table);
        }

        var counters = new TableCounters(table);
        var mapper = run.SalesMapper!;

        await foreach (var page in run.Pager.ReadPagesAsync(
                           new KeysetRequest(source.Object, source.Columns, plan.PageColumn, WithChangePredicate(source.Filters, plan)),
                           cancellationToken))
        {
            var batch = new Dictionary<string, SalesMasterRecord>(StringComparer.Ordinal);
            foreach (var row in page)
            {
                counters.Read++;
                var mapped = kind == SalesMasterKind.Pharmacy ? mapper.MapPharmacy(row) : mapper.MapRepresentative(row);
                if (mapped.RejectReason is not null)
                {
                    counters.Reject(mapped.RejectReason, PurchaseRowMapper.KeyOf(row, source.KeyColumns));
                    continue;
                }

                batch[mapped.Record!.SourceKey] = mapped.Record;
            }

            if (batch.Count == 0)
            {
                continue;
            }

            var (inserted, updated) = await UpsertSalesMastersAsync(run, kind, batch.Values.ToList(), cancellationToken);
            counters.Inserted += inserted;
            counters.Updated += updated;
            await StageKeysAsync(run, kind == SalesMasterKind.Pharmacy ? StagePharmacySql : StageRepresentativeSql,
                batch.Keys.ToArray(), cancellationToken);
        }

        counters.EnsureWithinRejectLimit(run.Request.MaxRejectedRows);

        if (plan.DeleteScope == DeleteScope.AllUnseen)
        {
            counters.Deleted = await DeleteUnseenSalesMastersAsync(run, kind, cancellationToken);
        }

        await SaveStateAsync(run, table, new ChangeMarker(ChangeStrategy.Full, null), null, fullRead: true, state, cancellationToken);
        return counters.ToCounts();
    }

    private static async Task<(int Inserted, int Updated)> UpsertSalesMastersAsync(
        RunState run,
        SalesMasterKind kind,
        IReadOnlyList<SalesMasterRecord> records,
        CancellationToken cancellationToken)
    {
        var cmd = kind == SalesMasterKind.Pharmacy ? Cmd(run.Connection, run.Tx, UpsertPharmacySql) : Cmd(run.Connection, run.Tx, UpsertRepresentativeSql);
        cmd.Parameters.AddWithValue("keys", records.Select(r => r.SourceKey).ToArray());
        cmd.Parameters.AddWithValue("names", records.Select(r => r.NameFa).ToArray());
        if (kind == SalesMasterKind.Pharmacy)
        {
            cmd.Parameters.AddWithValue("codes", records.Select(r => r.Code).ToArray());
            cmd.Parameters.AddWithValue("actives", records.Select(r => r.IsActiveSource is null ? null : (r.IsActiveSource.Value ? "true" : "false")).ToArray());
            cmd.Parameters.AddWithValue("types", records.Select(r => r.Type).ToArray());
        }

        cmd.Parameters.AddWithValue("synced_at", run.Request.StartedAt);
        await using (cmd)
        {
            return await ReadCountsAsync(cmd, cancellationToken);
        }
    }

    private static async Task<int> DeleteUnseenSalesMastersAsync(RunState run, SalesMasterKind kind, CancellationToken cancellationToken)
    {
        if (kind == SalesMasterKind.Pharmacy)
        {
            await using (var detachSales = Cmd(run.Connection, run.Tx, DetachPharmacySalesDocumentsSql))
            {
                await detachSales.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var detachReceivable = Cmd(run.Connection, run.Tx, DetachPharmacyReceivablesSql))
            {
                await detachReceivable.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var delete = Cmd(run.Connection, run.Tx, DeleteUnseenPharmaciesSql))
            {
                return Convert.ToInt32(await delete.ExecuteScalarAsync(cancellationToken));
            }
        }

        await using (var detach = Cmd(run.Connection, run.Tx, DetachRepresentativeSalesDocumentsSql))
        {
            await detach.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var delete = Cmd(run.Connection, run.Tx, DeleteUnseenRepresentativesSql))
        {
            return Convert.ToInt32(await delete.ExecuteScalarAsync(cancellationToken));
        }
    }

    /// <summary>
    /// Sales invoice/return headers: the Release 1 document rules — full read (idWatermark/full) or
    /// changed rows plus a key-only pass (rowversion/modifiedAt) so deletions reach the copy; deleted
    /// headers cascade their lines (ON DELETE CASCADE) into the line deleted count.
    /// </summary>
    private async Task<SyncTableCounts> SyncSalesDocumentsAsync(
        RunState run,
        string table,
        SalesDocumentSource source,
        string docType,
        CancellationToken cancellationToken)
    {
        var state = run.StateOf(table);
        var plan = IncrementalPlanner.PlanTable(source.Key, source.Change, state, run.IsFullRun || run.ForceFullSales, isDocument: true);
        if (plan.FullRead)
        {
            run.FullSalesReadTables.Add(table);
        }

        var tracker = new ChangeTracker(source.Change, source.KeyColumns[0], run.ForceFullSales ? null : state.Watermark);
        var counters = new TableCounters(table);
        var mapper = run.SalesMapper!;
        var rejectedKeys = new List<string>();

        await foreach (var page in run.Pager.ReadPagesAsync(
                           new KeysetRequest(source.Object, source.Columns, plan.PageColumn, WithChangePredicate(source.Filters, plan)),
                           cancellationToken))
        {
            var batch = new Dictionary<string, SalesDocumentRecord>(StringComparer.Ordinal);
            foreach (var row in page)
            {
                counters.Read++;
                var keyText = PurchaseRowMapper.KeyOf(row, source.KeyColumns);
                if (!tracker.Observe(row))
                {
                    counters.Reject("change-marker-invalid", keyText);
                    AddRejectedKey(rejectedKeys, keyText);
                    continue;
                }

                var mapped = docType == SalesMapping.InvoiceDocType ? mapper.MapInvoice(row) : mapper.MapReturn(row);
                if (mapped.RejectReason is not null)
                {
                    counters.Reject(mapped.RejectReason, keyText);
                    AddRejectedKey(rejectedKeys, keyText);
                    continue;
                }

                batch[mapped.Record!.SourceKey] = mapped.Record;
            }

            if (batch.Count == 0)
            {
                continue;
            }

            var (inserted, updated) = await UpsertSalesDocumentsAsync(run, batch.Values.ToList(), cancellationToken);
            counters.Inserted += inserted;
            counters.Updated += updated;
            await StageSalesDocumentsAsync(run, docType, batch.Keys.ToArray(), cancellationToken);
        }

        if (plan.KeyPass)
        {
            await StageAllSalesDocumentKeysAsync(run, source, docType, cancellationToken);
        }

        counters.EnsureWithinRejectLimit(run.Request.MaxRejectedRows);

        if (plan.KeyPass && rejectedKeys.Count > 0)
        {
            var (documents, salesLines, returnLines) = await DeleteRejectedSalesDocumentsAsync(run, docType, rejectedKeys, cancellationToken);
            counters.Deleted += documents;
            run.CascadedSalesLineDeletes += salesLines;
            run.CascadedSalesReturnLineDeletes += returnLines;
        }

        if (plan.DeleteScope == DeleteScope.AllUnseen)
        {
            var (documents, salesLines, returnLines) = await DeleteUnseenSalesDocumentsAsync(run, docType, cancellationToken);
            counters.Deleted += documents;
            run.CascadedSalesLineDeletes += salesLines;
            run.CascadedSalesReturnLineDeletes += returnLines;
        }

        await SaveStateAsync(run, table, source.Change, tracker.Watermark, plan.FullRead, state, cancellationToken);
        return counters.ToCounts();
    }

    private static async Task StageAllSalesDocumentKeysAsync(
        RunState run,
        SalesDocumentSource source,
        string docType,
        CancellationToken cancellationToken)
    {
        await foreach (var page in run.Pager.ReadPagesAsync(
                           new KeysetRequest(source.Object, source.KeyColumns, source.Key, source.Filters),
                           cancellationToken))
        {
            var keys = page
                .Select(row => PurchaseRowMapper.KeyOf(row, source.KeyColumns))
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (keys.Length > 0)
            {
                await StageSalesDocumentsAsync(run, docType, keys, cancellationToken);
            }
        }
    }

    private static async Task<(int Inserted, int Updated)> UpsertSalesDocumentsAsync(
        RunState run,
        IReadOnlyList<SalesDocumentRecord> records,
        CancellationToken cancellationToken)
    {
        var cmd = Cmd(run.Connection, run.Tx, UpsertSalesDocumentSql);
        cmd.Parameters.AddWithValue("keys", records.Select(r => r.SourceKey).ToArray());
        cmd.Parameters.AddWithValue("types", records.Select(r => r.DocType).ToArray());
        cmd.Parameters.AddWithValue("numbers", records.Select(r => r.DocNumber).ToArray());
        cmd.Parameters.AddWithValue("pharmacies", records.Select(r => r.PharmacySourceKey).ToArray());
        cmd.Parameters.AddWithValue("representatives", records.Select(r => r.RepresentativeSourceKey).ToArray());
        cmd.Parameters.AddWithValue("dates", records.Select(r => r.DocumentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("jys", records.Select(r => r.JalaliYear.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("jms", records.Select(r => r.JalaliMonth.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("jds", records.Select(r => r.JalaliDay.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("cancelled", records.Select(r => r.Cancelled ? "true" : "false").ToArray());
        cmd.Parameters.AddWithValue("discounts", records.Select(r => r.DocDiscount.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("taxes", records.Select(r => r.Tax?.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("synced_at", run.Request.StartedAt);
        await using (cmd)
        {
            return await ReadCountsAsync(cmd, cancellationToken);
        }
    }

    /// <summary>
    /// Deletes local sales documents of one type whose key was not staged by this run (a full read or
    /// the key-only pass). Returns the document count and the sales lines removed with them by
    /// ON DELETE CASCADE (sync_log, T025).
    /// </summary>
    private static async Task<(int Documents, int SalesLines, int ReturnLines)> DeleteUnseenSalesDocumentsAsync(RunState run, string docType, CancellationToken cancellationToken)
    {
        await using var cmd = Cmd(run.Connection, run.Tx, DeleteUnseenSalesDocumentsSql);
        cmd.Parameters.AddWithValue("doc_type", docType);
        return await ReadSalesDeleteCountsAsync(cmd, cancellationToken);
    }

    private static async Task<(int Documents, int SalesLines, int ReturnLines)> DeleteRejectedSalesDocumentsAsync(
        RunState run,
        string docType,
        IReadOnlyList<string> keys,
        CancellationToken cancellationToken)
    {
        await using var cmd = Cmd(run.Connection, run.Tx, DeleteRejectedSalesDocumentsSql);
        cmd.Parameters.AddWithValue("doc_type", docType);
        cmd.Parameters.AddWithValue("keys", keys.Distinct(StringComparer.Ordinal).ToArray());
        return await ReadSalesDeleteCountsAsync(cmd, cancellationToken);
    }

    /// <summary>Reads the (documents, cascaded sales lines, cascaded return lines) triple of a sales header delete.</summary>
    private static async Task<(int Documents, int SalesLines, int ReturnLines)> ReadSalesDeleteCountsAsync(NpgsqlCommand cmd, CancellationToken cancellationToken)
    {
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return (0, 0, 0);
        }

        return (checked((int)reader.GetInt64(0)), checked((int)reader.GetInt64(1)), checked((int)reader.GetInt64(2)));
    }

    /// <summary>
    /// Sales lines. Like the headers, the table is read in full (idWatermark/full) or through its change
    /// marker plus a key-only pass (rowversion/modifiedAt); a line is stored only when its document key
    /// resolves to exactly one synced sales document type, and lines removed with their header are
    /// counted in the deleted rows (ON DELETE CASCADE + the unseen-key diff).
    /// </summary>
    private async Task<SyncTableCounts> SyncSalesLinesAsync(
        RunState run,
        string table,
        SalesLineSource source,
        CancellationToken cancellationToken)
    {
        var state = run.StateOf(table);
        var plan = IncrementalPlanner.PlanTable(source.Key, source.Change, state, run.IsFullRun || run.ForceFullSales, isDocument: true);
        if (plan.FullRead)
        {
            run.FullSalesReadTables.Add(table);
        }

        var tracker = new ChangeTracker(source.Change, source.KeyColumns[0], run.ForceFullSales ? null : state.Watermark);
        var counters = new TableCounters(table);
        var mapper = run.SalesMapper!;
        var documents = await LoadSalesDocumentIndexAsync(run, cancellationToken);
        var rejectedPairs = new List<(string Document, string Key)>();

        await foreach (var page in run.Pager.ReadPagesAsync(
                           new KeysetRequest(source.Object, source.Columns, plan.PageColumn, WithChangePredicate(Array.Empty<MabnaFilter>(), plan)),
                           cancellationToken))
        {
            var batch = new Dictionary<(long Document, string Key), (string DocumentKey, SalesLineRecord Record)>();
            foreach (var row in page)
            {
                counters.Read++;

                // Invoice lines attach only to synced invoice headers; lines of other source
                // documents (or keys resolving only to a return) are skipped before mapping.
                var documentKey = PurchaseRowMapper.KeyOf(row, source.DocumentKey);
                if (documentKey is not null)
                {
                    documents.TryGetValue(documentKey, out var known);
                    var (skip, note) = SalesLineDocumentDisposition(known is not null, known?.Invoice is not null, known?.Return is not null);
                    if (skip)
                    {
                        counters.Note(note!);
                        continue;
                    }
                }

                var keyText = PurchaseRowMapper.KeyOf(row, source.KeyColumns);
                if (!tracker.Observe(row))
                {
                    counters.Reject("change-marker-invalid", keyText);
                    AddRejectedLinePair(rejectedPairs, documentKey, keyText);
                    continue;
                }

                var mapped = mapper.MapLine(row);
                if (mapped.RejectReason is not null)
                {
                    counters.Reject(mapped.RejectReason, keyText);
                    AddRejectedLinePair(rejectedPairs, documentKey, keyText);
                    continue;
                }

                var record = mapped.Record!;
                var documentId = documents[record.DocumentSourceKey].Invoice!.Value;
                if (mapped.Warning is not null)
                {
                    counters.Warnings++;
                }

                batch[(documentId, record.SourceKey)] = (record.DocumentSourceKey, record);
            }

            if (batch.Count == 0)
            {
                continue;
            }

            var (inserted, updated) = await UpsertSalesLinesAsync(run, batch, cancellationToken);
            counters.Inserted += inserted;
            counters.Updated += updated;
            await StageSalesLinesAsync(run, batch.Keys, cancellationToken);
        }

        if (plan.KeyPass)
        {
            // Stage every (document, line) source key, not only the changed rows, so the deletes below
            // see the whole source (the same rule as the headers).
            await StageAllSalesLineKeysAsync(run, source, cancellationToken);
        }

        counters.EnsureWithinRejectLimit(run.Request.MaxRejectedRows);

        if (plan.KeyPass && rejectedPairs.Count > 0)
        {
            counters.Deleted += await DeleteRejectedSalesLinesAsync(run, rejectedPairs, cancellationToken);
        }

        // Lines removed with their header (ON DELETE CASCADE) are counted here too (FR-009).
        counters.Deleted += run.CascadedSalesLineDeletes;
        if (plan.DeleteScope == DeleteScope.AllUnseen)
        {
            await using (var delete = Cmd(run.Connection, run.Tx, DeleteUnseenSalesLinesSql))
            {
                counters.Deleted += Convert.ToInt32(await delete.ExecuteScalarAsync(cancellationToken));
            }
        }

        await SaveStateAsync(run, table, source.Change, tracker.Watermark, plan.FullRead, state, cancellationToken);
        return counters.ToCounts();
    }

    private static void AddRejectedLinePair(List<(string Document, string Key)> pairs, string? documentKey, string? lineKey)
    {
        if (documentKey is not null && lineKey is not null)
        {
            pairs.Add((documentKey, lineKey));
        }
    }

    private static async Task StageAllSalesLineKeysAsync(
        RunState run,
        SalesLineSource source,
        CancellationToken cancellationToken)
    {
        await foreach (var page in run.Pager.ReadPagesAsync(
                           new KeysetRequest(source.Object, [.. source.KeyColumns, .. source.DocumentKey], source.Key, Array.Empty<MabnaFilter>()),
                           cancellationToken))
        {
            var pairs = new List<(long Document, string Key)>();
            foreach (var row in page)
            {
                var documentKey = PurchaseRowMapper.KeyOf(row, source.DocumentKey);
                var lineKey = PurchaseRowMapper.KeyOf(row, source.KeyColumns);
                if (documentKey is null || lineKey is null)
                {
                    continue;
                }

                var documentId = ResolveSalesInvoiceDocumentId(run, documentKey);
                if (documentId is not null)
                {
                    pairs.Add((documentId.Value, lineKey));
                }
            }

            if (pairs.Count > 0)
            {
                await StageSalesLinesAsync(run, pairs, cancellationToken);
            }
        }
    }

    /// <summary>The stored invoice header id of a source key, when a synced invoice header has that key.</summary>
    private static long? ResolveSalesInvoiceDocumentId(RunState run, string documentKey) =>
        run.SalesDocumentIndex!.TryGetValue(documentKey, out var ids) ? ids.Invoice : null;

    /// <summary>The stored return header id of a source key, when a synced return header has that key.</summary>
    private static long? ResolveSalesReturnDocumentId(RunState run, string documentKey) =>
        run.SalesDocumentIndex!.TryGetValue(documentKey, out var ids) ? ids.Return : null;

    /// <summary>Invoice line attachment: attach to an invoice id; skip unknown keys or return-only keys.</summary>
    internal static (bool Skip, string? Note) SalesLineDocumentDisposition(bool known, bool hasInvoice, bool hasReturn)
    {
        if (!known || (!hasInvoice && !hasReturn))
        {
            return (true, "non-sales-document");
        }

        if (!hasInvoice)
        {
            return (true, "non-invoice-document");
        }

        return (false, null);
    }

    /// <summary>Return line attachment: only a synced return header attaches; everything else is skipped, never rejected.</summary>
    internal static (bool Skip, string? Note) SalesReturnLineDocumentDisposition(bool known, bool hasReturn) =>
        known && hasReturn ? (false, null) : (true, "non-return-document");

    private static async Task<(int Inserted, int Updated)> UpsertSalesLinesAsync(
        RunState run,
        Dictionary<(long Document, string Key), (string DocumentKey, SalesLineRecord Record)> batch,
        CancellationToken cancellationToken)
    {
        var rows = batch.Values.Select(v => v.Record).ToList();
        var cmd = Cmd(run.Connection, run.Tx, UpsertSalesLineSql);
        cmd.Parameters.AddWithValue("docs", batch.Keys.Select(k => k.Document.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("keys", rows.Select(r => r.SourceKey).ToArray());
        cmd.Parameters.AddWithValue("products", rows.Select(r => r.ProductSourceKey).ToArray());
        cmd.Parameters.AddWithValue("quantities", rows.Select(r => r.Quantity?.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("grosses", rows.Select(r => r.GrossAmount.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("discounts", rows.Select(r => r.LineDiscount.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("priceWasNulls", rows.Select(r => r.PriceWasNull ? "true" : "false").ToArray());
        await using (cmd)
        {
            return await ReadCountsAsync(cmd, cancellationToken);
        }
    }

    private static async Task<int> DeleteRejectedSalesLinesAsync(
        RunState run,
        IReadOnlyList<(string Document, string Key)> pairs,
        CancellationToken cancellationToken)
    {
        if (pairs.Count == 0)
        {
            return 0;
        }

        await using var cmd = Cmd(run.Connection, run.Tx, DeleteRejectedSalesLinesSql);
        cmd.Parameters.AddWithValue("docKeys", pairs.Select(p => p.Document).Distinct(StringComparer.Ordinal).ToArray());
        cmd.Parameters.AddWithValue("keys", pairs.Select(p => p.Key).Distinct(StringComparer.Ordinal).ToArray());
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken));
    }

    /// <summary>
    /// Sales return lines. Read from the shared inventory-line table per the map's strategy, but a
    /// row is stored only when its document key resolves to a synced return header; foreign rows
    /// (purchase lines, vendor returns, other operations) are skipped before mapping and never
    /// reject. Lines removed with their return header are counted through the separate cascade.
    /// </summary>
    private async Task<SyncTableCounts> SyncSalesReturnLinesAsync(
        RunState run,
        string table,
        SalesReturnLineSource source,
        CancellationToken cancellationToken)
    {
        var state = run.StateOf(table);
        var plan = IncrementalPlanner.PlanTable(source.Key, source.Change, state, run.IsFullRun || run.ForceFullSales, isDocument: true);
        if (plan.FullRead)
        {
            run.FullSalesReadTables.Add(table);
        }

        var tracker = new ChangeTracker(source.Change, source.KeyColumns[0], run.ForceFullSales ? null : state.Watermark);
        var counters = new TableCounters(table);
        var mapper = run.SalesMapper!;
        var documents = await LoadSalesDocumentIndexAsync(run, cancellationToken);
        var rejectedPairs = new List<(string Document, string Key)>();

        await foreach (var page in run.Pager.ReadPagesAsync(
                           new KeysetRequest(source.Object, source.Columns, plan.PageColumn, WithChangePredicate(Array.Empty<MabnaFilter>(), plan)),
                           cancellationToken))
        {
            var batch = new Dictionary<(long Document, string Key), (string DocumentKey, SalesReturnLineRecord Record)>();
            foreach (var row in page)
            {
                counters.Read++;

                // Every row in the shared table whose header is not a synced sales return is
                // expected (purchase lines, vendor returns, other operations): skip it before
                // mapping/change/reject counting, never a reject or Data-quality issue.
                var documentKey = PurchaseRowMapper.KeyOf(row, source.DocumentKey);
                SalesDocumentIds? known = null;
                if (documentKey is not null)
                {
                    documents.TryGetValue(documentKey, out known);
                }

                var (skip, note) = SalesReturnLineDocumentDisposition(known is not null, known?.Return is not null);
                if (skip)
                {
                    counters.Note(note!);
                    continue;
                }

                var keyText = PurchaseRowMapper.KeyOf(row, source.KeyColumns);
                if (!tracker.Observe(row))
                {
                    counters.Reject("change-marker-invalid", keyText);
                    AddRejectedLinePair(rejectedPairs, documentKey, keyText);
                    continue;
                }

                var mapped = mapper.MapReturnLine(row);
                if (mapped.RejectReason is not null)
                {
                    counters.Reject(mapped.RejectReason, keyText);
                    AddRejectedLinePair(rejectedPairs, documentKey, keyText);
                    continue;
                }

                var record = mapped.Record!;
                var documentId = known!.Return!.Value;
                if (mapped.Warning is not null)
                {
                    counters.Warnings++;
                }

                batch[(documentId, record.SourceKey)] = (record.DocumentSourceKey, record);
            }

            if (batch.Count == 0)
            {
                continue;
            }

            var (inserted, updated) = await UpsertSalesReturnLinesAsync(run, batch, cancellationToken);
            counters.Inserted += inserted;
            counters.Updated += updated;
            await StageSalesReturnLinesAsync(run, batch.Keys, cancellationToken);
        }

        if (plan.KeyPass)
        {
            await StageAllSalesReturnLineKeysAsync(run, source, cancellationToken);
        }

        counters.EnsureWithinRejectLimit(run.Request.MaxRejectedRows);

        if (plan.KeyPass && rejectedPairs.Count > 0)
        {
            counters.Deleted += await DeleteRejectedSalesReturnLinesAsync(run, rejectedPairs, cancellationToken);
        }

        counters.Deleted += run.CascadedSalesReturnLineDeletes;
        if (plan.DeleteScope == DeleteScope.AllUnseen)
        {
            await using var delete = Cmd(run.Connection, run.Tx, DeleteUnseenSalesReturnLinesSql);
            counters.Deleted += Convert.ToInt32(await delete.ExecuteScalarAsync(cancellationToken));
        }

        await SaveStateAsync(run, table, source.Change, tracker.Watermark, plan.FullRead, state, cancellationToken);
        return counters.ToCounts();
    }

    private static async Task StageAllSalesReturnLineKeysAsync(
        RunState run,
        SalesReturnLineSource source,
        CancellationToken cancellationToken)
    {
        await foreach (var page in run.Pager.ReadPagesAsync(
                           new KeysetRequest(source.Object, [.. source.KeyColumns, .. source.DocumentKey], source.Key, Array.Empty<MabnaFilter>()),
                           cancellationToken))
        {
            var pairs = new List<(long Document, string Key)>();
            foreach (var row in page)
            {
                var documentKey = PurchaseRowMapper.KeyOf(row, source.DocumentKey);
                var lineKey = PurchaseRowMapper.KeyOf(row, source.KeyColumns);
                if (documentKey is null || lineKey is null)
                {
                    continue;
                }

                var documentId = ResolveSalesReturnDocumentId(run, documentKey);
                if (documentId is not null)
                {
                    pairs.Add((documentId.Value, lineKey));
                }
            }

            if (pairs.Count > 0)
            {
                await StageSalesReturnLinesAsync(run, pairs, cancellationToken);
            }
        }
    }

    private static async Task<(int Inserted, int Updated)> UpsertSalesReturnLinesAsync(
        RunState run,
        Dictionary<(long Document, string Key), (string DocumentKey, SalesReturnLineRecord Record)> batch,
        CancellationToken cancellationToken)
    {
        var rows = batch.Values.Select(v => v.Record).ToList();
        var cmd = Cmd(run.Connection, run.Tx, UpsertSalesReturnLineSql);
        cmd.Parameters.AddWithValue("docs", batch.Keys.Select(k => k.Document.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("keys", rows.Select(r => r.SourceKey).ToArray());
        cmd.Parameters.AddWithValue("products", rows.Select(r => r.ProductSourceKey).ToArray());
        cmd.Parameters.AddWithValue("quantities", rows.Select(r => r.Quantity?.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("grosses", rows.Select(r => r.GrossAmount.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("discounts", rows.Select(r => r.LineDiscount.ToString(CultureInfo.InvariantCulture)).ToArray());
        await using (cmd)
        {
            return await ReadCountsAsync(cmd, cancellationToken);
        }
    }

    private static async Task<int> DeleteRejectedSalesReturnLinesAsync(
        RunState run,
        IReadOnlyList<(string Document, string Key)> pairs,
        CancellationToken cancellationToken)
    {
        if (pairs.Count == 0)
        {
            return 0;
        }

        await using var cmd = Cmd(run.Connection, run.Tx, DeleteRejectedSalesReturnLinesSql);
        cmd.Parameters.AddWithValue("docKeys", pairs.Select(p => p.Document).Distinct(StringComparer.Ordinal).ToArray());
        cmd.Parameters.AddWithValue("keys", pairs.Select(p => p.Key).Distinct(StringComparer.Ordinal).ToArray());
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken));
    }

    private static async Task StageSalesReturnLinesAsync(
        RunState run,
        IEnumerable<(long Document, string Key)> pairs,
        CancellationToken cancellationToken)
    {
        var pairList = pairs.ToList();
        await using var cmd = Cmd(run.Connection, run.Tx, StageSalesReturnLineSql);
        cmd.Parameters.AddWithValue("docs", pairList.Select(p => p.Document.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("keys", pairList.Select(p => p.Key).ToArray());
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<Dictionary<string, SalesDocumentIds>> LoadSalesDocumentIndexAsync(RunState run, CancellationToken cancellationToken)
    {
        var index = new Dictionary<string, SalesDocumentIds>(StringComparer.Ordinal);
        await using var cmd = Cmd(run.Connection, run.Tx, "SELECT doc_type, source_key, document_id FROM mabna.sales_document");
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var docType = reader.GetString(0);
            var key = reader.GetString(1);
            var id = reader.GetInt64(2);
            index.TryGetValue(key, out var current);
            current ??= new SalesDocumentIds(null, null);
            index[key] = docType == SalesMapping.InvoiceDocType
                ? current with { Invoice = id }
                : current with { Return = id };
        }

        run.SalesDocumentIndex = index;
        return index;
    }

    /// <summary>Receivable documents: small tables read in full with a key diff (the financial pattern).</summary>
    private async Task<SyncTableCounts> SyncReceivableDocumentsAsync(
        RunState run,
        string table,
        ReceivableDocumentSource source,
        CancellationToken cancellationToken)
    {
        var counters = new TableCounters(table);
        var mapper = run.SalesMapper!;
        var rejectedKeys = new List<string>();

        await foreach (var page in run.Pager.ReadPagesAsync(
                           new KeysetRequest(source.Object, source.Columns, source.Key, source.Filters),
                           cancellationToken))
        {
            var batch = new Dictionary<string, ReceivableDocumentRecord>(StringComparer.Ordinal);
            foreach (var row in page)
            {
                counters.Read++;
                var keyText = PurchaseRowMapper.KeyOf(row, source.KeyColumns);
                var mapped = mapper.MapReceivableDocument(row);
                if (mapped.RejectReason is not null)
                {
                    counters.Reject(mapped.RejectReason, keyText);
                    AddRejectedKey(rejectedKeys, keyText);
                    continue;
                }

                batch[mapped.Record!.SourceKey] = mapped.Record;
            }

            if (batch.Count == 0)
            {
                continue;
            }

            var (inserted, updated) = await UpsertReceivableDocumentsAsync(run, batch.Values.ToList(), cancellationToken);
            counters.Inserted += inserted;
            counters.Updated += updated;
            await StageKeysAsync(run, StageReceivableDocumentSql, batch.Keys.ToArray(), cancellationToken);
        }

        counters.EnsureWithinRejectLimit(run.Request.MaxRejectedRows);

        if (rejectedKeys.Count > 0)
        {
            // A full read stages every source key, so the unseen-key delete below already drops the
            // stale copies of rejected rows; nothing extra to delete here.
        }

        await using (var delete = Cmd(run.Connection, run.Tx, DeleteUnseenReceivableDocumentsSql))
        {
            counters.Deleted = Convert.ToInt32(await delete.ExecuteScalarAsync(cancellationToken));
        }

        await SaveStateAsync(run, table, new ChangeMarker(ChangeStrategy.Full, null), null, fullRead: true, run.StateOf(table), cancellationToken);
        return counters.ToCounts();
    }

    private static async Task<(int Inserted, int Updated)> UpsertReceivableDocumentsAsync(
        RunState run,
        IReadOnlyList<ReceivableDocumentRecord> records,
        CancellationToken cancellationToken)
    {
        var cmd = Cmd(run.Connection, run.Tx, UpsertReceivableDocumentSql);
        cmd.Parameters.AddWithValue("keys", records.Select(r => r.SourceKey).ToArray());
        cmd.Parameters.AddWithValue("numbers", records.Select(r => r.DocNumber).ToArray());
        cmd.Parameters.AddWithValue("pharmacies", records.Select(r => r.PharmacySourceKey).ToArray());
        cmd.Parameters.AddWithValue("dates", records.Select(r => r.DocumentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("jys", records.Select(r => r.JalaliYear.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("jms", records.Select(r => r.JalaliMonth.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("jds", records.Select(r => r.JalaliDay.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("amounts", records.Select(r => r.Amount?.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("cancelled", records.Select(r => r.Cancelled ? "true" : "false").ToArray());
        cmd.Parameters.AddWithValue("synced_at", run.Request.StartedAt);
        await using (cmd)
        {
            return await ReadCountsAsync(cmd, cancellationToken);
        }
    }

    /// <summary>Receivable cheques: read in full with a key diff; a missing issue date keeps NULL date parts.</summary>
    private async Task<SyncTableCounts> SyncReceivableChequesAsync(
        RunState run,
        string table,
        ReceivableChequeSource source,
        CancellationToken cancellationToken)
    {
        var counters = new TableCounters(table);
        var mapper = run.SalesMapper!;

        await foreach (var page in run.Pager.ReadPagesAsync(
                           new KeysetRequest(source.Object, source.Columns, source.Key, source.Filters),
                           cancellationToken))
        {
            var batch = new Dictionary<string, ReceivableChequeRecord>(StringComparer.Ordinal);
            foreach (var row in page)
            {
                counters.Read++;
                var keyText = PurchaseRowMapper.KeyOf(row, source.KeyColumns);
                var mapped = mapper.MapReceivableCheque(row);
                if (mapped.RejectReason is not null)
                {
                    counters.Reject(mapped.RejectReason, keyText);
                    continue;
                }

                batch[mapped.Record!.SourceKey] = mapped.Record;
            }

            if (batch.Count == 0)
            {
                continue;
            }

            var (inserted, updated) = await UpsertReceivableChequesAsync(run, batch.Values.ToList(), cancellationToken);
            counters.Inserted += inserted;
            counters.Updated += updated;
            await StageKeysAsync(run, StageReceivableChequeSql, batch.Keys.ToArray(), cancellationToken);
        }

        counters.EnsureWithinRejectLimit(run.Request.MaxRejectedRows);

        await using (var delete = Cmd(run.Connection, run.Tx, DeleteUnseenReceivableChequesSql))
        {
            counters.Deleted = Convert.ToInt32(await delete.ExecuteScalarAsync(cancellationToken));
        }

        await SaveStateAsync(run, table, new ChangeMarker(ChangeStrategy.Full, null), null, fullRead: true, run.StateOf(table), cancellationToken);
        return counters.ToCounts();
    }

    private static async Task<(int Inserted, int Updated)> UpsertReceivableChequesAsync(
        RunState run,
        IReadOnlyList<ReceivableChequeRecord> records,
        CancellationToken cancellationToken)
    {
        var cmd = Cmd(run.Connection, run.Tx, UpsertReceivableChequeSql);
        cmd.Parameters.AddWithValue("keys", records.Select(r => r.SourceKey).ToArray());
        cmd.Parameters.AddWithValue("pharmacies", records.Select(r => r.PharmacySourceKey).ToArray());
        cmd.Parameters.AddWithValue("issue_dates", records.Select(r => r.IssueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("jys", records.Select(r => r.JalaliYear?.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("jms", records.Select(r => r.JalaliMonth?.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("jds", records.Select(r => r.JalaliDay?.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("due_dates", records.Select(r => r.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("amounts", records.Select(r => r.Amount?.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("types", records.Select(r => r.InstrumentType).ToArray());
        cmd.Parameters.AddWithValue("states", records.Select(r => r.State).ToArray());
        cmd.Parameters.AddWithValue("cancelled", records.Select(r => r.Cancelled ? "true" : "false").ToArray());
        cmd.Parameters.AddWithValue("synced_at", run.Request.StartedAt);
        await using (cmd)
        {
            return await ReadCountsAsync(cmd, cancellationToken);
        }
    }

    private async Task<SyncTableCounts> SyncFinancialAsync(
        RunState run,
        string table,
        object source,
        VendorFinancialRowMapper mapper,
        CancellationToken cancellationToken)
    {
        var (objectName, columns, keyColumn, filters) = source switch
        {
            PayableDocumentSource d => (d.Object, d.Columns, d.Key, d.Filters),
            PayableChequeSource c => (c.Object, c.Columns, c.Key, c.Filters),
            VendorPaymentSource p => (p.Object, p.Columns, p.Key, p.Filters),
            PaymentAllocationSource a => (a.Object, a.Columns, a.Key, Array.Empty<MabnaFilter>()),
            _ => throw new InvalidOperationException("unknown financial source type"),
        };

        // Financial tables are small and read in full on every run (the masters' pattern): the key diff replaces
        // changed rows and the staged keys delete rows that are gone or were rejected at the source.
        var counters = new TableCounters(table);
        var stageSql = StageFinancialSql(table);

        await foreach (var page in run.Pager.ReadPagesAsync(
                           new KeysetRequest(objectName, columns, keyColumn, filters),
                           cancellationToken))
        {
            var batch = new List<(string Key, object Record)>(page.Count);
            foreach (var row in page)
            {
                counters.Read++;
                var keyText = PurchaseRowMapper.KeyText(row.Get(keyColumn));
                var mapped = MapFinancial(row, source, mapper);
                if (mapped.RejectReason is not null)
                {
                    counters.Reject(mapped.RejectReason, keyText);
                    continue;
                }

                batch.Add((keyText!, mapped.Record!));
            }

            if (batch.Count == 0)
            {
                continue;
            }

            var (inserted, updated) = await UpsertFinancialAsync(run, table, batch, cancellationToken);
            counters.Inserted += inserted;
            counters.Updated += updated;
            await StageKeysAsync(run, stageSql, batch.Select(item => item.Key).Distinct(StringComparer.Ordinal).ToArray(), cancellationToken);
        }

        counters.EnsureWithinRejectLimit(run.Request.MaxRejectedRows);

        await using (var delete = Cmd(run.Connection, run.Tx, DeleteUnseenFinancialSql(table)))
        {
            counters.Deleted = Convert.ToInt32(await delete.ExecuteScalarAsync(cancellationToken));
        }

        await SaveStateAsync(run, table, new ChangeMarker(ChangeStrategy.Full, null), null, fullRead: true,
            run.StateOf(table), cancellationToken);
        return counters.ToCounts();
    }

    private static MappedRow<object> MapFinancial(SourceRow row, object source, VendorFinancialRowMapper mapper) =>
        source switch
        {
            PayableDocumentSource => Wrap(mapper.MapPayableDocument(row)),
            PayableChequeSource => Wrap(mapper.MapPayableCheque(row)),
            VendorPaymentSource => Wrap(mapper.MapVendorPayment(row)),
            PaymentAllocationSource => Wrap(mapper.MapPaymentAllocation(row)),
            _ => new MappedRow<object>(null, "source-unknown"),
        };

    private static MappedRow<object> Wrap<T>(MappedRow<T> mapped) where T : class =>
        new(mapped.Record, mapped.RejectReason, mapped.Warning);

    private static async Task<(int Inserted, int Updated)> UpsertFinancialAsync(
        RunState run,
        string table,
        List<(string Key, object Record)> batch,
        CancellationToken cancellationToken)
    {
        var cmd = Cmd(run.Connection, run.Tx, UpsertFinancialSql(table));
        cmd.Parameters.AddWithValue("synced_at", run.Request.StartedAt);
        switch (table)
        {
            case LogicalTables.PayableDocument:
            {
                var rows = batch.Select(item => (PayableDocumentRecord)item.Record).ToList();
                cmd.Parameters.AddWithValue("keys", rows.Select(r => r.SourceKey).ToArray());
                cmd.Parameters.AddWithValue("vendors", rows.Select(r => r.VendorSourceKey).ToArray());
                cmd.Parameters.AddWithValue("dates", rows.Select(r => r.DocDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToArray());
                cmd.Parameters.AddWithValue("jys", rows.Select(r => r.JalaliYear.ToString(CultureInfo.InvariantCulture)).ToArray());
                cmd.Parameters.AddWithValue("jms", rows.Select(r => r.JalaliMonth.ToString(CultureInfo.InvariantCulture)).ToArray());
                cmd.Parameters.AddWithValue("jds", rows.Select(r => r.JalaliDay.ToString(CultureInfo.InvariantCulture)).ToArray());
                cmd.Parameters.AddWithValue("numbers", rows.Select(r => r.DocNumber).ToArray());
                cmd.Parameters.AddWithValue("remainings", rows.Select(r => r.RemainingAmount.ToString(CultureInfo.InvariantCulture)).ToArray());
                cmd.Parameters.AddWithValue("cancelled", rows.Select(r => r.Cancelled ? "true" : "false").ToArray());
                break;
            }

            case LogicalTables.PayableCheque:
            {
                var rows = batch.Select(item => (PayableChequeRecord)item.Record).ToList();
                cmd.Parameters.AddWithValue("keys", rows.Select(r => r.SourceKey).ToArray());
                cmd.Parameters.AddWithValue("vendors", rows.Select(r => r.VendorSourceKey).ToArray());
                cmd.Parameters.AddWithValue("dates", rows.Select(r => r.IssueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToArray());
                cmd.Parameters.AddWithValue("jys", rows.Select(r => r.JalaliYear.ToString(CultureInfo.InvariantCulture)).ToArray());
                cmd.Parameters.AddWithValue("jms", rows.Select(r => r.JalaliMonth.ToString(CultureInfo.InvariantCulture)).ToArray());
                cmd.Parameters.AddWithValue("jds", rows.Select(r => r.JalaliDay.ToString(CultureInfo.InvariantCulture)).ToArray());
                cmd.Parameters.AddWithValue("references", rows.Select(r => r.Reference).ToArray());
                cmd.Parameters.AddWithValue("types", rows.Select(r => r.InstrumentType).ToArray());
                cmd.Parameters.AddWithValue("states", rows.Select(r => r.State).ToArray());
                cmd.Parameters.AddWithValue("amounts", rows.Select(r => r.Amount.ToString(CultureInfo.InvariantCulture)).ToArray());
                cmd.Parameters.AddWithValue("remainings", rows.Select(r => r.RemainingAmount.ToString(CultureInfo.InvariantCulture)).ToArray());
                cmd.Parameters.AddWithValue("cleared", rows.Select(r => r.ClearedAt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToArray());
                cmd.Parameters.AddWithValue("cancelled", rows.Select(r => r.Cancelled ? "true" : "false").ToArray());
                break;
            }

            case LogicalTables.VendorPayment:
            {
                var rows = batch.Select(item => (VendorPaymentRecord)item.Record).ToList();
                cmd.Parameters.AddWithValue("keys", rows.Select(r => r.SourceKey).ToArray());
                cmd.Parameters.AddWithValue("vendors", rows.Select(r => r.VendorSourceKey).ToArray());
                cmd.Parameters.AddWithValue("dates", rows.Select(r => r.PaidAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToArray());
                cmd.Parameters.AddWithValue("jys", rows.Select(r => r.JalaliYear.ToString(CultureInfo.InvariantCulture)).ToArray());
                cmd.Parameters.AddWithValue("jms", rows.Select(r => r.JalaliMonth.ToString(CultureInfo.InvariantCulture)).ToArray());
                cmd.Parameters.AddWithValue("jds", rows.Select(r => r.JalaliDay.ToString(CultureInfo.InvariantCulture)).ToArray());
                cmd.Parameters.AddWithValue("references", rows.Select(r => r.Reference).ToArray());
                cmd.Parameters.AddWithValue("types", rows.Select(r => r.InstrumentType).ToArray());
                cmd.Parameters.AddWithValue("amounts", rows.Select(r => r.Amount.ToString(CultureInfo.InvariantCulture)).ToArray());
                cmd.Parameters.AddWithValue("instruments", rows.Select(r => r.InstrumentSourceKey).ToArray());
                cmd.Parameters.AddWithValue("cancelled", rows.Select(r => r.Cancelled ? "true" : "false").ToArray());
                break;
            }

            case LogicalTables.PaymentAllocation:
            {
                var rows = batch.Select(item => (PaymentAllocationRecord)item.Record).ToList();
                cmd.Parameters.AddWithValue("keys", rows.Select(r => r.SourceKey).ToArray());
                cmd.Parameters.AddWithValue("instruments", rows.Select(r => r.InstrumentSourceKey).ToArray());
                cmd.Parameters.AddWithValue("vendors", rows.Select(r => r.VendorSourceKey).ToArray());
                cmd.Parameters.AddWithValue("amounts", rows.Select(r => r.Amount.ToString(CultureInfo.InvariantCulture)).ToArray());
                break;
            }

            default:
                throw new InvalidOperationException("unknown financial table " + table);
        }

        await using (cmd)
        {
            return await ReadCountsAsync(cmd, cancellationToken);
        }
    }

    private async Task<SyncTableCounts> SyncLinesAsync(RunState run, CancellationToken cancellationToken)
    {
        var source = run.Mapping.Line;
        var counters = new TableCounters(LogicalTables.Line);
        var documents = await LoadDocumentIndexAsync(run, cancellationToken);

        await foreach (var page in run.Pager.ReadPagesAsync(
                           new KeysetRequest(source.Object, source.Columns, source.Key, Array.Empty<MabnaFilter>()),
                           cancellationToken))
        {
            var batch = new Dictionary<(long Document, string Key), (string DocumentKey, LineRecord Record)>();
            foreach (var row in page)
            {
                counters.Read++;

                // The line table also holds lines of non-purchase documents (sales, transfers). Skip those
                // before mapping, so their contents can never reject rows or fail the purchase sync.
                var documentKey = PurchaseRowMapper.KeyOf(row, source.DocumentKey);
                if (documentKey is not null &&
                    (!documents.TryGetValue(documentKey, out var known) || (known.Invoice is null && known.Return is null)))
                {
                    counters.Note("non-purchase-document");
                    continue;
                }

                var mapped = run.Mapper.MapLine(row);
                if (mapped.RejectReason is not null)
                {
                    counters.Reject(mapped.RejectReason, PurchaseRowMapper.KeyOf(row, source.KeyColumns));
                    continue;
                }

                var record = mapped.Record!;
                var ids = documents[record.DocumentSourceKey];

                if (ids.Invoice is not null && ids.Return is not null)
                {
                    counters.Reject("ambiguous-document", record.SourceKey);
                    continue;
                }

                var documentId = (ids.Invoice ?? ids.Return)!.Value;
                if (mapped.Warning is not null)
                {
                    counters.Warnings++;
                }

                batch[(documentId, record.SourceKey)] = (record.DocumentSourceKey, record);
            }

            if (batch.Count == 0)
            {
                continue;
            }

            var (inserted, updated) = await UpsertLinesAsync(run, batch, cancellationToken);
            counters.Inserted += inserted;
            counters.Updated += updated;
            await StageLinesAsync(run, batch.Keys, cancellationToken);
        }

        counters.EnsureWithinRejectLimit(run.Request.MaxRejectedRows);

        // Lines are always read in full, so every stored line that was not read is gone at the source.
        // Lines removed with their header (ON DELETE CASCADE) are counted here too (T106, FR-009).
        counters.Deleted += run.CascadedLineDeletes;
        await using (var delete = Cmd(run.Connection, run.Tx, DeleteUnseenLinesSql))
        {
            counters.Deleted += Convert.ToInt32(await delete.ExecuteScalarAsync(cancellationToken));
        }

        await SaveStateAsync(run, LogicalTables.Line, new ChangeMarker(ChangeStrategy.Full, null), null, fullRead: true, run.StateOf(LogicalTables.Line), cancellationToken);
        return counters.ToCounts();
    }

    private static async Task<(int Inserted, int Updated)> UpsertLinesAsync(
        RunState run,
        Dictionary<(long Document, string Key), (string DocumentKey, LineRecord Record)> batch,
        CancellationToken cancellationToken)
    {
        var rows = batch.Values.Select(v => v.Record).ToList();
        var cmd = Cmd(run.Connection, run.Tx, UpsertLineSql);
        cmd.Parameters.AddWithValue("docs", batch.Keys.Select(k => k.Document.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("keys", rows.Select(r => r.SourceKey).ToArray());
        cmd.Parameters.AddWithValue("products", rows.Select(r => r.ProductSourceKey).ToArray());
        cmd.Parameters.AddWithValue("quantities", rows.Select(r => r.Quantity?.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("grosses", rows.Select(r => r.GrossAmount.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("discounts", rows.Select(r => r.LineDiscount.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("vats", rows.Select(r => r.VatAmount?.ToString(CultureInfo.InvariantCulture)).ToArray());
        await using (cmd)
        {
            return await ReadCountsAsync(cmd, cancellationToken);
        }
    }

    private async Task<Dictionary<string, DocumentIds>> LoadDocumentIndexAsync(RunState run, CancellationToken cancellationToken)
    {
        var index = new Dictionary<string, DocumentIds>(StringComparer.Ordinal);
        await using var cmd = Cmd(run.Connection, run.Tx, "SELECT doc_type, source_key, document_id FROM mabna.purchase_document");
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var docType = reader.GetString(0);
            var key = reader.GetString(1);
            var id = reader.GetInt64(2);
            index.TryGetValue(key, out var current);
            current ??= new DocumentIds(null, null);
            index[key] = docType == "invoice"
                ? current with { Invoice = id }
                : current with { Return = id };
        }

        return index;
    }

    private sealed record DocumentIds(long? Invoice, long? Return);

    /// <summary>Synced sales document ids of one source key, by type (spec 010 line linking).</summary>
    private sealed record SalesDocumentIds(long? Invoice, long? Return);

    // ---------------------------------------------------------------- shared SQL helpers

    private static async Task StageKeysAsync(RunState run, string sql, string[] keys, CancellationToken cancellationToken)
    {
        await using var cmd = Cmd(run.Connection, run.Tx, sql);
        cmd.Parameters.AddWithValue("keys", keys);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task StageDocumentsAsync(RunState run, string docType, string[] keys, CancellationToken cancellationToken)
    {
        await using var cmd = Cmd(run.Connection, run.Tx, StageDocumentSql);
        cmd.Parameters.AddWithValue("types", keys.Select(_ => docType).ToArray());
        cmd.Parameters.AddWithValue("keys", keys);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task StageSalesDocumentsAsync(RunState run, string docType, string[] keys, CancellationToken cancellationToken)
    {
        await using var cmd = Cmd(run.Connection, run.Tx, StageSalesDocumentSql);
        cmd.Parameters.AddWithValue("types", keys.Select(_ => docType).ToArray());
        cmd.Parameters.AddWithValue("keys", keys);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task StageSalesLinesAsync(
        RunState run,
        IEnumerable<(long Document, string Key)> lines,
        CancellationToken cancellationToken)
    {
        var list = lines.ToList();
        await using var cmd = Cmd(run.Connection, run.Tx, StageSalesLineSql);
        cmd.Parameters.AddWithValue("docs", list.Select(l => l.Document.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("keys", list.Select(l => l.Key).ToArray());
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task StageLinesAsync(
        RunState run,
        IEnumerable<(long Document, string Key)> lines,
        CancellationToken cancellationToken)
    {
        var list = lines.ToList();
        await using var cmd = Cmd(run.Connection, run.Tx, StageLineSql);
        cmd.Parameters.AddWithValue("docs", list.Select(l => l.Document.ToString(CultureInfo.InvariantCulture)).ToArray());
        cmd.Parameters.AddWithValue("keys", list.Select(l => l.Key).ToArray());
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<(int Inserted, int Updated)> ReadCountsAsync(NpgsqlCommand cmd, CancellationToken cancellationToken)
    {
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return (0, 0);
        }

        return (checked((int)reader.GetInt64(0)), checked((int)reader.GetInt64(1)));
    }

    /// <summary>
    /// Saves the table's watermark and last full load in the same transaction as its rows.
    /// A full read sets <c>last_full_load_at</c>; an incremental read keeps the previous value.
    /// </summary>
    private static async Task SaveStateAsync(
        RunState run,
        string table,
        ChangeMarker marker,
        string? watermark,
        bool fullRead,
        TableSyncState previous,
        CancellationToken cancellationToken)
    {
        var lastFull = fullRead ? run.Request.StartedAt : previous.LastFullLoadAt;
        await using var cmd = Cmd(run.Connection, run.Tx, SaveSourceRecordSql);
        cmd.Parameters.AddWithValue("system", SyncVocabulary.SourceSystem);
        cmd.Parameters.AddWithValue("table", table);
        cmd.Parameters.AddWithValue("strategy", SyncVocabulary.StrategyText(marker.Strategy));
        cmd.Parameters.AddWithValue("watermark", (object?)watermark ?? DBNull.Value);
        cmd.Parameters.AddWithValue("last_full", (object?)lastFull ?? DBNull.Value);
        cmd.Parameters.AddWithValue("recorded_at", run.Request.StartedAt);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
        run.RecordState(table, new TableSyncState(watermark, lastFull));
    }

    private static async Task<Dictionary<string, TableSyncState>> LoadStatesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction tx,
        CancellationToken cancellationToken)
    {
        var states = new Dictionary<string, TableSyncState>(StringComparer.Ordinal);
        await using var cmd = Cmd(connection, tx,
            "SELECT table_logical, watermark, last_full_load_at FROM source_record WHERE source_system = @system");
        cmd.Parameters.AddWithValue("system", SyncVocabulary.SourceSystem);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            states[reader.GetString(0)] = new TableSyncState(
                reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetFieldValue<DateTimeOffset>(2));
        }

        return states;
    }

    /// <summary>Repoints vendor and product references after the masters are final.</summary>
    private static async Task RelinkAsync(NpgsqlConnection connection, NpgsqlTransaction tx, CancellationToken cancellationToken)
    {
        await using (var vendors = Cmd(connection, tx, RelinkVendorSql))
        {
            await vendors.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var products = Cmd(connection, tx, RelinkProductSql))
        {
            await products.ExecuteNonQueryAsync(cancellationToken);
        }

        // Phase 6: the financial tables also hold the source vendor key; ids follow the final master.
        foreach (var sql in RelinkFinancialSqls)
        {
            await using var financial = Cmd(connection, tx, sql);
            await financial.ExecuteNonQueryAsync(cancellationToken);
        }

        // Phase 8: sales documents, receivables and lines hold source keys; ids follow the final masters.
        foreach (var sql in RelinkSalesSqls)
        {
            await using var sales = Cmd(connection, tx, sql);
            await sales.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static readonly string[] RelinkFinancialSqls =
    [
        "UPDATE mabna.payable_document d " +
        "SET vendor_id = (SELECT v.vendor_id FROM mabna.vendor v WHERE v.source_key = d.vendor_source_key) " +
        "WHERE d.vendor_id IS DISTINCT FROM (SELECT v.vendor_id FROM mabna.vendor v WHERE v.source_key = d.vendor_source_key)",
        "UPDATE mabna.payable_cheque c " +
        "SET vendor_id = (SELECT v.vendor_id FROM mabna.vendor v WHERE v.source_key = c.vendor_source_key) " +
        "WHERE c.vendor_id IS DISTINCT FROM (SELECT v.vendor_id FROM mabna.vendor v WHERE v.source_key = c.vendor_source_key)",
        "UPDATE mabna.vendor_payment p " +
        "SET vendor_id = (SELECT v.vendor_id FROM mabna.vendor v WHERE v.source_key = p.vendor_source_key) " +
        "WHERE p.vendor_id IS DISTINCT FROM (SELECT v.vendor_id FROM mabna.vendor v WHERE v.source_key = p.vendor_source_key)",
    ];

    private static NpgsqlCommand Cmd(NpgsqlConnection connection, NpgsqlTransaction tx, string sql) =>
        new(sql, connection, tx);

    private static long? ParseId(string? text) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

    private static IReadOnlyList<MabnaFilter> WithChangePredicate(IReadOnlyList<MabnaFilter> filters, TablePlan plan)
    {
        if (plan.ChangePredicate is null)
        {
            return filters;
        }

        var list = filters.ToList();
        list.Add(plan.ChangePredicate);
        return list;
    }

    private sealed class RunState(
        NpgsqlConnection connection,
        NpgsqlTransaction tx,
        SyncRunRequest request,
        PurchaseMapping mapping,
        PurchaseRowMapper mapper,
        KeysetPager pager,
        Dictionary<string, TableSyncState> states)
    {
        public NpgsqlConnection Connection { get; } = connection;

        public NpgsqlTransaction Tx { get; } = tx;

        public SyncRunRequest Request { get; } = request;

        public PurchaseMapping Mapping { get; } = mapping;

        /// <summary>Release 2 mapping/mapper, set before the sales tables are synced (spec 010).</summary>
        public SalesMapping? SalesMapping { get; set; }

        public SalesRowMapper? SalesMapper { get; set; }

        public PurchaseRowMapper Mapper { get; } = mapper;

        public KeysetPager Pager { get; } = pager;

        /// <summary>Source key -> synced sales document ids of this run's copy (line linking, spec 010).</summary>
        public Dictionary<string, SalesDocumentIds>? SalesDocumentIndex { get; set; }

        /// <summary>Purchase lines removed by ON DELETE CASCADE when their header was deleted in this run.</summary>
        public int CascadedLineDeletes { get; set; }

        /// <summary>Sales lines removed by ON DELETE CASCADE when their header was deleted in this run.</summary>
        public int CascadedSalesLineDeletes { get; set; }

        /// <summary>Sales return lines removed by ON DELETE CASCADE when their return header was deleted in this run.</summary>
        public int CascadedSalesReturnLineDeletes { get; set; }

        /// <summary>True when the synced sales copy predates the current sales-copy format (forced full read).</summary>
        public bool ForceFullSales { get; set; }

        /// <summary>Logical sales tables fully read in this run (their signatures are written in the sync transaction).</summary>
        public HashSet<string> FullSalesReadTables { get; } = new(StringComparer.Ordinal);

        public bool IsFullRun => Request.Mode == SyncRunMode.Full;

        public TableSyncState StateOf(string table) =>
            states.TryGetValue(table, out var state) ? state : TableSyncState.Unloaded;

        /// <summary>Keeps the in-memory state in step with the row saved in this transaction.</summary>
        public void RecordState(string table, TableSyncState state) => states[table] = state;
    }

    /// <summary>
    /// Per-table counters. <see cref="SyncTableCounts.Detail"/> holds reason codes, counts and up to
    /// <see cref="SampleLimit"/> rejected source keys with their reason (keys are identifiers, never names or values).
    /// </summary>
    private sealed class TableCounters(string table)
    {
        private const int SampleLimit = 20;

        private readonly SortedDictionary<string, int> _rejects = new(StringComparer.Ordinal);
        private readonly SortedDictionary<string, int> _notes = new(StringComparer.Ordinal);
        private readonly List<string> _samples = new();

        public int Read { get; set; }

        public int Inserted { get; set; }

        public int Updated { get; set; }

        public int Deleted { get; set; }

        public int Rejected { get; private set; }

        public int Warnings { get; set; }

        public void Reject(string reason, string? key = null)
        {
            Rejected++;
            Count(_rejects, reason);
            if (_samples.Count < SampleLimit)
            {
                _samples.Add($"{key ?? "-"}:{reason}");
            }
        }

        public void Note(string code) => Count(_notes, code);

        private static void Count(SortedDictionary<string, int> counts, string code)
        {
            counts.TryGetValue(code, out var current);
            counts[code] = current + 1;
        }

        public void EnsureWithinRejectLimit(int maxRejected)
        {
            if (Rejected > maxRejected)
            {
                throw new SyncRowsRejectedException(
                    $"{table}: {Rejected} rows rejected ({string.Join(", ", _rejects.Select(kv => $"{kv.Key}={kv.Value}"))}); " +
                    $"limit is {maxRejected}. Sync__MaxRejectedRows.");
            }
        }

        public SyncTableCounts ToCounts()
        {
            var parts = _rejects.Select(kv => $"rejected:{kv.Key}={kv.Value}")
                .Concat(_notes.Select(kv => $"{kv.Key}={kv.Value}"))
                .ToList();
            if (_samples.Count > 0)
            {
                parts.Add($"rejected-sample[{string.Join(",", _samples)}]");
            }

            return new SyncTableCounts(table, Read, Inserted, Updated, Deleted, Rejected, Warnings,
                parts.Count == 0 ? null : string.Join("; ", parts));
        }
    }

    /// <summary>
    /// Watermark tracking for one table. The value is the largest change marker seen in this run,
    /// combined with the stored one; a row whose marker cannot be read fails its own check.
    /// </summary>
    private sealed class ChangeTracker
    {
        private readonly ChangeMarker _marker;
        private readonly string _keyColumn;
        private long? _id;
        private byte[]? _rowversion;
        private DateTime? _modifiedAt;

        public ChangeTracker(ChangeMarker marker, string keyColumn, string? previous)
        {
            _marker = marker;
            _keyColumn = keyColumn;
            switch (marker.Strategy)
            {
                case ChangeStrategy.IdWatermark:
                    _id = ParseId(previous);
                    break;
                case ChangeStrategy.Rowversion when !string.IsNullOrWhiteSpace(previous):
                    _rowversion = IncrementalPlanner.RowversionFromText(previous);
                    break;
                case ChangeStrategy.ModifiedAt when !string.IsNullOrWhiteSpace(previous):
                    _modifiedAt = IncrementalPlanner.ModifiedAtFromText(previous);
                    break;
            }
        }

        public bool Observe(SourceRow row)
        {
            switch (_marker.Strategy)
            {
                case ChangeStrategy.IdWatermark:
                {
                    var raw = row.Get(_marker.Column ?? _keyColumn);
                    if (!PurchaseRowMapper.TryDecimal(raw, out var number) ||
                        number != decimal.Truncate(number) || number < 0 || number > long.MaxValue)
                    {
                        return false;
                    }

                    _id = IncrementalPlanner.NextIdWatermark(_id, [(long)number]);
                    return true;
                }

                case ChangeStrategy.Rowversion when _marker.Column is not null:
                {
                    if (row.Get(_marker.Column) is not byte[] bytes)
                    {
                        return false;
                    }

                    var next = IncrementalPlanner.NextRowversionWatermark(
                        _rowversion is null ? null : IncrementalPlanner.RowversionText(_rowversion),
                        [bytes]);
                    _rowversion = next is null ? null : IncrementalPlanner.RowversionFromText(next);
                    return true;
                }

                case ChangeStrategy.ModifiedAt when _marker.Column is not null:
                {
                    var value = row.Get(_marker.Column);
                    DateTime modified;
                    switch (value)
                    {
                        case DateTime dt:
                            modified = dt;
                            break;
                        case string text when DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed):
                            modified = parsed;
                            break;
                        default:
                            return false;
                    }

                    var next = IncrementalPlanner.NextModifiedAtWatermark(
                        _modifiedAt?.ToString("O", CultureInfo.InvariantCulture),
                        [modified]);
                    _modifiedAt = next is null ? null : IncrementalPlanner.ModifiedAtFromText(next);
                    return true;
                }

                default:
                    return true;
            }
        }

        public string? Watermark => _marker.Strategy switch
        {
            ChangeStrategy.IdWatermark => _id?.ToString(CultureInfo.InvariantCulture),
            ChangeStrategy.Rowversion => _rowversion is null ? null : IncrementalPlanner.RowversionText(_rowversion),
            ChangeStrategy.ModifiedAt => _modifiedAt?.ToString("O", CultureInfo.InvariantCulture),
            _ => null,
        };
    }

    // ---------------------------------------------------------------- SQL

    private const string StageTablesSql = """
        CREATE TEMP TABLE stage_vendor (source_key text PRIMARY KEY) ON COMMIT DROP;
        CREATE TEMP TABLE stage_product (source_key text PRIMARY KEY) ON COMMIT DROP;
        CREATE TEMP TABLE stage_category (source_key text PRIMARY KEY) ON COMMIT DROP;
        CREATE TEMP TABLE stage_document (doc_type text NOT NULL, source_key text NOT NULL, PRIMARY KEY (doc_type, source_key)) ON COMMIT DROP;
        CREATE TEMP TABLE stage_line (document_id bigint NOT NULL, source_key text NOT NULL, PRIMARY KEY (document_id, source_key)) ON COMMIT DROP;
        CREATE TEMP TABLE stage_payable_document (source_key text PRIMARY KEY) ON COMMIT DROP;
        CREATE TEMP TABLE stage_payable_cheque (source_key text PRIMARY KEY) ON COMMIT DROP;
        CREATE TEMP TABLE stage_vendor_payment (source_key text PRIMARY KEY) ON COMMIT DROP;
        CREATE TEMP TABLE stage_payment_allocation (source_key text PRIMARY KEY) ON COMMIT DROP;
        CREATE TEMP TABLE stage_pharmacy (source_key text PRIMARY KEY) ON COMMIT DROP;
        CREATE TEMP TABLE stage_sales_representative (source_key text PRIMARY KEY) ON COMMIT DROP;
        CREATE TEMP TABLE stage_sales_document (doc_type text NOT NULL, source_key text NOT NULL, PRIMARY KEY (doc_type, source_key)) ON COMMIT DROP;
        CREATE TEMP TABLE stage_sales_line (document_id bigint NOT NULL, source_key text NOT NULL, PRIMARY KEY (document_id, source_key)) ON COMMIT DROP;
        CREATE TEMP TABLE stage_sales_return_line (document_id bigint NOT NULL, source_key text NOT NULL, PRIMARY KEY (document_id, source_key)) ON COMMIT DROP;
        CREATE TEMP TABLE stage_receivable_document (source_key text PRIMARY KEY) ON COMMIT DROP;
        CREATE TEMP TABLE stage_receivable_cheque (source_key text PRIMARY KEY) ON COMMIT DROP;
        """;

    private const string StageVendorSql =
        "INSERT INTO stage_vendor (source_key) SELECT k FROM unnest(@keys::text[]) AS x(k) ON CONFLICT DO NOTHING";

    private const string StageProductSql =
        "INSERT INTO stage_product (source_key) SELECT k FROM unnest(@keys::text[]) AS x(k) ON CONFLICT DO NOTHING";

    private const string StageCategorySql =
        "INSERT INTO stage_category (source_key) SELECT k FROM unnest(@keys::text[]) AS x(k) ON CONFLICT DO NOTHING";

    private const string StageDocumentSql =
        "INSERT INTO stage_document (doc_type, source_key) SELECT t, k FROM unnest(@types::text[], @keys::text[]) AS x(t, k) ON CONFLICT DO NOTHING";

    private const string StageLineSql =
        "INSERT INTO stage_line (document_id, source_key) SELECT d::bigint, k FROM unnest(@docs::text[], @keys::text[]) AS x(d, k) ON CONFLICT DO NOTHING";

    /// <summary>Stage table of a financial table (a fixed name of the four Phase 6 tables, never user input).</summary>
    private static string StageFinancialSql(string table) =>
        "INSERT INTO stage_" + table + " (source_key) SELECT k FROM unnest(@keys::text[]) AS x(k) ON CONFLICT DO NOTHING";

    /// <summary>Deletes the rows of a financial table this run did not stage (gone at the source, or rejected).</summary>
    private static string DeleteUnseenFinancialSql(string table) =>
        "WITH gone AS (DELETE FROM mabna." + table + " t " +
        "WHERE NOT EXISTS (SELECT 1 FROM stage_" + table + " s WHERE s.source_key = t.source_key) " +
        "RETURNING 1) SELECT count(*) FROM gone";

    // ---------------------------------------------------------------- sales SQL (Phase 8, spec 010)

    private const string StagePharmacySql =
        "INSERT INTO stage_pharmacy (source_key) SELECT k FROM unnest(@keys::text[]) AS x(k) ON CONFLICT DO NOTHING";

    private const string StageRepresentativeSql =
        "INSERT INTO stage_sales_representative (source_key) SELECT k FROM unnest(@keys::text[]) AS x(k) ON CONFLICT DO NOTHING";

    private const string StageSalesDocumentSql =
        "INSERT INTO stage_sales_document (doc_type, source_key) SELECT t, k FROM unnest(@types::text[], @keys::text[]) AS x(t, k) ON CONFLICT DO NOTHING";

    private const string StageSalesLineSql =
        "INSERT INTO stage_sales_line (document_id, source_key) SELECT d::bigint, k FROM unnest(@docs::text[], @keys::text[]) AS x(d, k) ON CONFLICT DO NOTHING";

    private const string StageSalesReturnLineSql =
        "INSERT INTO stage_sales_return_line (document_id, source_key) SELECT d::bigint, k FROM unnest(@docs::text[], @keys::text[]) AS x(d, k) ON CONFLICT DO NOTHING";

    private const string StageReceivableDocumentSql =
        "INSERT INTO stage_receivable_document (source_key) SELECT k FROM unnest(@keys::text[]) AS x(k) ON CONFLICT DO NOTHING";

    private const string StageReceivableChequeSql =
        "INSERT INTO stage_receivable_cheque (source_key) SELECT k FROM unnest(@keys::text[]) AS x(k) ON CONFLICT DO NOTHING";

    private const string UpsertPharmacySql = """
        WITH up AS (
            INSERT INTO mabna.pharmacy (source_key, name_fa, code, is_active_source, type_value, synced_at)
            SELECT k, n, NULLIF(c, ''), NULLIF(a, '')::boolean, NULLIF(t, ''), @synced_at
            FROM unnest(@keys::text[], @names::text[], @codes::text[], @actives::text[], @types::text[]) AS x(k, n, c, a, t)
            ON CONFLICT (source_key) DO UPDATE
                SET name_fa = EXCLUDED.name_fa,
                    code = EXCLUDED.code,
                    is_active_source = EXCLUDED.is_active_source,
                    type_value = EXCLUDED.type_value,
                    synced_at = EXCLUDED.synced_at
                WHERE (mabna.pharmacy.name_fa, mabna.pharmacy.code, mabna.pharmacy.is_active_source,
                       mabna.pharmacy.type_value)
                      IS DISTINCT FROM (EXCLUDED.name_fa, EXCLUDED.code, EXCLUDED.is_active_source, EXCLUDED.type_value)
            RETURNING (xmax = 0) AS inserted
        )
        SELECT count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up
        """;

    private const string UpsertRepresentativeSql = """
        WITH up AS (
            INSERT INTO mabna.sales_representative (source_key, name_fa, synced_at)
            SELECT k, n, @synced_at
            FROM unnest(@keys::text[], @names::text[]) AS x(k, n)
            ON CONFLICT (source_key) DO UPDATE
                SET name_fa = EXCLUDED.name_fa,
                    synced_at = EXCLUDED.synced_at
                WHERE mabna.sales_representative.name_fa IS DISTINCT FROM EXCLUDED.name_fa
            RETURNING (xmax = 0) AS inserted
        )
        SELECT count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up
        """;

    private const string DetachPharmacySalesDocumentsSql = """
        UPDATE mabna.sales_document SET pharmacy_id = NULL
        WHERE pharmacy_id IN (SELECT p.pharmacy_id FROM mabna.pharmacy p
                              WHERE NOT EXISTS (SELECT 1 FROM stage_pharmacy s WHERE s.source_key = p.source_key))
        """;

    private const string DetachPharmacyReceivablesSql = """
        UPDATE mabna.receivable_document SET pharmacy_id = NULL
        WHERE pharmacy_id IN (SELECT p.pharmacy_id FROM mabna.pharmacy p
                              WHERE NOT EXISTS (SELECT 1 FROM stage_pharmacy s WHERE s.source_key = p.source_key));
        UPDATE mabna.receivable_cheque SET pharmacy_id = NULL
        WHERE pharmacy_id IN (SELECT p.pharmacy_id FROM mabna.pharmacy p
                              WHERE NOT EXISTS (SELECT 1 FROM stage_pharmacy s WHERE s.source_key = p.source_key))
        """;

    private const string DeleteUnseenPharmaciesSql = """
        WITH gone AS (
            DELETE FROM mabna.pharmacy p
            WHERE NOT EXISTS (SELECT 1 FROM stage_pharmacy s WHERE s.source_key = p.source_key)
            RETURNING 1)
        SELECT count(*) FROM gone
        """;

    private const string DetachRepresentativeSalesDocumentsSql = """
        UPDATE mabna.sales_document SET representative_id = NULL
        WHERE representative_id IN (SELECT r.representative_id FROM mabna.sales_representative r
                                    WHERE NOT EXISTS (SELECT 1 FROM stage_sales_representative s WHERE s.source_key = r.source_key))
        """;

    private const string DeleteUnseenRepresentativesSql = """
        WITH gone AS (
            DELETE FROM mabna.sales_representative r
            WHERE NOT EXISTS (SELECT 1 FROM stage_sales_representative s WHERE s.source_key = r.source_key)
            RETURNING 1)
        SELECT count(*) FROM gone
        """;

    private const string UpsertSalesDocumentSql = """
        WITH up AS (
            INSERT INTO mabna.sales_document
                (source_key, doc_type, doc_number, pharmacy_source_key, representative_source_key,
                 doc_date, jalali_year, jalali_month, jalali_day, cancelled, doc_discount, tax_amount, synced_at)
            SELECT k, t, n, ph, r, d::date, jy::smallint, jm::smallint, jd::smallint, c::boolean, dd::numeric, tx::numeric, @synced_at
            FROM unnest(@keys::text[], @types::text[], @numbers::text[], @pharmacies::text[], @representatives::text[],
                        @dates::text[], @jys::text[], @jms::text[], @jds::text[], @cancelled::text[], @discounts::text[],
                        @taxes::text[])
                AS x(k, t, n, ph, r, d, jy, jm, jd, c, dd, tx)
            ON CONFLICT (doc_type, source_key) DO UPDATE
                SET doc_number = EXCLUDED.doc_number,
                    pharmacy_source_key = EXCLUDED.pharmacy_source_key,
                    representative_source_key = EXCLUDED.representative_source_key,
                    doc_date = EXCLUDED.doc_date,
                    jalali_year = EXCLUDED.jalali_year,
                    jalali_month = EXCLUDED.jalali_month,
                    jalali_day = EXCLUDED.jalali_day,
                    cancelled = EXCLUDED.cancelled,
                    doc_discount = EXCLUDED.doc_discount,
                    tax_amount = EXCLUDED.tax_amount,
                    synced_at = EXCLUDED.synced_at
                WHERE (mabna.sales_document.doc_number, mabna.sales_document.pharmacy_source_key,
                       mabna.sales_document.representative_source_key, mabna.sales_document.doc_date,
                       mabna.sales_document.jalali_year, mabna.sales_document.jalali_month,
                       mabna.sales_document.jalali_day, mabna.sales_document.cancelled,
                       mabna.sales_document.doc_discount, mabna.sales_document.tax_amount)
                      IS DISTINCT FROM
                      (EXCLUDED.doc_number, EXCLUDED.pharmacy_source_key, EXCLUDED.representative_source_key,
                       EXCLUDED.doc_date, EXCLUDED.jalali_year, EXCLUDED.jalali_month, EXCLUDED.jalali_day,
                       EXCLUDED.cancelled, EXCLUDED.doc_discount, EXCLUDED.tax_amount)
            RETURNING (xmax = 0) AS inserted
        )
        SELECT count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up
        """;

    private const string DeleteUnseenSalesDocumentsSql = """
        WITH gone AS (
            DELETE FROM mabna.sales_document p
            WHERE p.doc_type = @doc_type
              AND NOT EXISTS (SELECT 1 FROM stage_sales_document s WHERE s.doc_type = p.doc_type AND s.source_key = p.source_key)
            RETURNING p.document_id)
        SELECT (SELECT count(*) FROM gone),
               (SELECT count(*) FROM mabna.sales_line l WHERE l.document_id IN (SELECT g.document_id FROM gone g)),
               (SELECT count(*) FROM mabna.sales_return_line l WHERE l.document_id IN (SELECT g.document_id FROM gone g))
        """;

    private const string DeleteRejectedSalesDocumentsSql = """
        WITH gone AS (
            DELETE FROM mabna.sales_document p
            WHERE p.doc_type = @doc_type
              AND p.source_key = ANY(@keys::text[])
            RETURNING p.document_id)
        SELECT (SELECT count(*) FROM gone),
               (SELECT count(*) FROM mabna.sales_line l WHERE l.document_id IN (SELECT g.document_id FROM gone g)),
               (SELECT count(*) FROM mabna.sales_return_line l WHERE l.document_id IN (SELECT g.document_id FROM gone g))
        """;

    private const string UpsertSalesLineSql = """
        WITH up AS (
            INSERT INTO mabna.sales_line
                (document_id, source_key, product_source_key, quantity, gross_amount, line_discount, vat_amount, price_was_null)
            SELECT d::bigint, k, pk, q::numeric, g::numeric, ld::numeric, NULL::numeric, pwn::boolean
            FROM unnest(@docs::text[], @keys::text[], @products::text[], @quantities::text[], @grosses::text[],
                        @discounts::text[], @priceWasNulls::text[])
                AS x(d, k, pk, q, g, ld, pwn)
            ON CONFLICT (document_id, source_key) DO UPDATE
                SET product_source_key = EXCLUDED.product_source_key,
                    quantity = EXCLUDED.quantity,
                    gross_amount = EXCLUDED.gross_amount,
                    line_discount = EXCLUDED.line_discount,
                    vat_amount = NULL,
                    price_was_null = EXCLUDED.price_was_null
                WHERE (mabna.sales_line.product_source_key, mabna.sales_line.quantity,
                       mabna.sales_line.gross_amount, mabna.sales_line.line_discount,
                       mabna.sales_line.vat_amount, mabna.sales_line.price_was_null)
                      IS DISTINCT FROM
                      (EXCLUDED.product_source_key, EXCLUDED.quantity, EXCLUDED.gross_amount,
                       EXCLUDED.line_discount, NULL::numeric, EXCLUDED.price_was_null)
            RETURNING (xmax = 0) AS inserted
        )
        SELECT count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up
        """;

    private const string DeleteUnseenSalesLinesSql = """
        WITH gone AS (
            DELETE FROM mabna.sales_line l
            WHERE NOT EXISTS (SELECT 1 FROM stage_sales_line s WHERE s.document_id = l.document_id AND s.source_key = l.source_key)
            RETURNING 1)
        SELECT count(*) FROM gone
        """;

    private const string DeleteRejectedSalesLinesSql = """
        WITH gone AS (
            DELETE FROM mabna.sales_line l
            WHERE l.source_key = ANY(@keys::text[])
              AND l.document_id IN (SELECT d.document_id FROM mabna.sales_document d
                                    WHERE d.doc_type = 'invoice' AND d.source_key = ANY(@docKeys::text[]))
            RETURNING 1)
        SELECT count(*) FROM gone
        """;

    private const string UpsertSalesReturnLineSql = """
        WITH up AS (
            INSERT INTO mabna.sales_return_line
                (document_id, source_key, product_source_key, quantity, gross_amount, line_discount)
            SELECT d::bigint, k, pk, q::numeric, g::numeric, ld::numeric
            FROM unnest(@docs::text[], @keys::text[], @products::text[], @quantities::text[], @grosses::text[],
                        @discounts::text[])
                AS x(d, k, pk, q, g, ld)
            ON CONFLICT (document_id, source_key) DO UPDATE
                SET product_source_key = EXCLUDED.product_source_key,
                    quantity = EXCLUDED.quantity,
                    gross_amount = EXCLUDED.gross_amount,
                    line_discount = EXCLUDED.line_discount
                WHERE (mabna.sales_return_line.product_source_key, mabna.sales_return_line.quantity,
                       mabna.sales_return_line.gross_amount, mabna.sales_return_line.line_discount)
                      IS DISTINCT FROM
                      (EXCLUDED.product_source_key, EXCLUDED.quantity, EXCLUDED.gross_amount,
                       EXCLUDED.line_discount)
            RETURNING (xmax = 0) AS inserted
        )
        SELECT count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up
        """;

    private const string DeleteUnseenSalesReturnLinesSql = """
        WITH gone AS (
            DELETE FROM mabna.sales_return_line l
            WHERE NOT EXISTS (SELECT 1 FROM stage_sales_return_line s WHERE s.document_id = l.document_id AND s.source_key = l.source_key)
            RETURNING 1)
        SELECT count(*) FROM gone
        """;

    private const string DeleteRejectedSalesReturnLinesSql = """
        WITH gone AS (
            DELETE FROM mabna.sales_return_line l
            WHERE l.source_key = ANY(@keys::text[])
              AND l.document_id IN (SELECT d.document_id FROM mabna.sales_document d
                                    WHERE d.doc_type = 'return' AND d.source_key = ANY(@docKeys::text[]))
            RETURNING 1)
        SELECT count(*) FROM gone
        """;

    private const string UpsertReceivableDocumentSql = """
        WITH up AS (
            INSERT INTO mabna.receivable_document
                (source_key, doc_number, pharmacy_source_key, doc_date, jalali_year, jalali_month, jalali_day,
                 amount, cancelled, synced_at)
            SELECT k, n, ph, d::date, jy::smallint, jm::smallint, jd::smallint, a::numeric, c::boolean, @synced_at
            FROM unnest(@keys::text[], @numbers::text[], @pharmacies::text[], @dates::text[],
                        @jys::text[], @jms::text[], @jds::text[], @amounts::text[], @cancelled::text[])
                AS x(k, n, ph, d, jy, jm, jd, a, c)
            ON CONFLICT (source_key) DO UPDATE
                SET doc_number = EXCLUDED.doc_number,
                    pharmacy_source_key = EXCLUDED.pharmacy_source_key,
                    doc_date = EXCLUDED.doc_date,
                    jalali_year = EXCLUDED.jalali_year,
                    jalali_month = EXCLUDED.jalali_month,
                    jalali_day = EXCLUDED.jalali_day,
                    amount = EXCLUDED.amount,
                    cancelled = EXCLUDED.cancelled,
                    synced_at = EXCLUDED.synced_at
                WHERE (mabna.receivable_document.doc_number, mabna.receivable_document.pharmacy_source_key,
                       mabna.receivable_document.doc_date, mabna.receivable_document.jalali_year,
                       mabna.receivable_document.jalali_month, mabna.receivable_document.jalali_day,
                       mabna.receivable_document.amount, mabna.receivable_document.cancelled)
                      IS DISTINCT FROM
                      (EXCLUDED.doc_number, EXCLUDED.pharmacy_source_key, EXCLUDED.doc_date, EXCLUDED.jalali_year,
                       EXCLUDED.jalali_month, EXCLUDED.jalali_day, EXCLUDED.amount, EXCLUDED.cancelled)
            RETURNING (xmax = 0) AS inserted
        )
        SELECT count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up
        """;

    private const string DeleteUnseenReceivableDocumentsSql = """
        WITH gone AS (
            DELETE FROM mabna.receivable_document t
            WHERE NOT EXISTS (SELECT 1 FROM stage_receivable_document s WHERE s.source_key = t.source_key)
            RETURNING 1)
        SELECT count(*) FROM gone
        """;

    private const string UpsertReceivableChequeSql = """
        WITH up AS (
            INSERT INTO mabna.receivable_cheque
                (source_key, pharmacy_source_key, issue_date, jalali_year, jalali_month, jalali_day,
                 due_date, amount, instrument_type, state, cancelled, synced_at)
            SELECT k, ph, i::date, jy::smallint, jm::smallint, jd::smallint, du::date, a::numeric, it, st, c::boolean, @synced_at
            FROM unnest(@keys::text[], @pharmacies::text[], @issue_dates::text[], @jys::text[], @jms::text[], @jds::text[],
                        @due_dates::text[], @amounts::text[], @types::text[], @states::text[], @cancelled::text[])
                AS x(k, ph, i, jy, jm, jd, du, a, it, st, c)
            ON CONFLICT (source_key) DO UPDATE
                SET pharmacy_source_key = EXCLUDED.pharmacy_source_key,
                    issue_date = EXCLUDED.issue_date,
                    jalali_year = EXCLUDED.jalali_year,
                    jalali_month = EXCLUDED.jalali_month,
                    jalali_day = EXCLUDED.jalali_day,
                    due_date = EXCLUDED.due_date,
                    amount = EXCLUDED.amount,
                    instrument_type = EXCLUDED.instrument_type,
                    state = EXCLUDED.state,
                    cancelled = EXCLUDED.cancelled,
                    synced_at = EXCLUDED.synced_at
                WHERE (mabna.receivable_cheque.pharmacy_source_key, mabna.receivable_cheque.issue_date,
                       mabna.receivable_cheque.jalali_year, mabna.receivable_cheque.jalali_month,
                       mabna.receivable_cheque.jalali_day, mabna.receivable_cheque.due_date,
                       mabna.receivable_cheque.amount, mabna.receivable_cheque.instrument_type,
                       mabna.receivable_cheque.state, mabna.receivable_cheque.cancelled)
                      IS DISTINCT FROM
                      (EXCLUDED.pharmacy_source_key, EXCLUDED.issue_date, EXCLUDED.jalali_year,
                       EXCLUDED.jalali_month, EXCLUDED.jalali_day, EXCLUDED.due_date, EXCLUDED.amount,
                       EXCLUDED.instrument_type, EXCLUDED.state, EXCLUDED.cancelled)
            RETURNING (xmax = 0) AS inserted
        )
        SELECT count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up
        """;

    private const string DeleteUnseenReceivableChequesSql = """
        WITH gone AS (
            DELETE FROM mabna.receivable_cheque t
            WHERE NOT EXISTS (SELECT 1 FROM stage_receivable_cheque s WHERE s.source_key = t.source_key)
            RETURNING 1)
        SELECT count(*) FROM gone
        """;

    /// <summary>Sales/receivable rows keep their source keys; surrogate ids follow the final masters.</summary>
    private static readonly string[] RelinkSalesSqls =
    [
        "UPDATE mabna.sales_document d " +
        "SET pharmacy_id = (SELECT p.pharmacy_id FROM mabna.pharmacy p WHERE p.source_key = d.pharmacy_source_key) " +
        "WHERE d.pharmacy_id IS DISTINCT FROM (SELECT p.pharmacy_id FROM mabna.pharmacy p WHERE p.source_key = d.pharmacy_source_key)",
        "UPDATE mabna.sales_document d " +
        "SET representative_id = (SELECT r.representative_id FROM mabna.sales_representative r WHERE r.source_key = d.representative_source_key) " +
        "WHERE d.representative_id IS DISTINCT FROM (SELECT r.representative_id FROM mabna.sales_representative r WHERE r.source_key = d.representative_source_key)",
        "UPDATE mabna.receivable_document rd " +
        "SET pharmacy_id = (SELECT p.pharmacy_id FROM mabna.pharmacy p WHERE p.source_key = rd.pharmacy_source_key) " +
        "WHERE rd.pharmacy_id IS DISTINCT FROM (SELECT p.pharmacy_id FROM mabna.pharmacy p WHERE p.source_key = rd.pharmacy_source_key)",
        "UPDATE mabna.receivable_cheque c " +
        "SET pharmacy_id = (SELECT p.pharmacy_id FROM mabna.pharmacy p WHERE p.source_key = c.pharmacy_source_key) " +
        "WHERE c.pharmacy_id IS DISTINCT FROM (SELECT p.pharmacy_id FROM mabna.pharmacy p WHERE p.source_key = c.pharmacy_source_key)",
        "UPDATE mabna.sales_line l " +
        "SET product_id = (SELECT pr.product_id FROM mabna.product pr WHERE pr.source_key = l.product_source_key) " +
        "WHERE l.product_id IS DISTINCT FROM (SELECT pr.product_id FROM mabna.product pr WHERE pr.source_key = l.product_source_key)",
        "UPDATE mabna.sales_return_line l " +
        "SET product_id = (SELECT pr.product_id FROM mabna.product pr WHERE pr.source_key = l.product_source_key) " +
        "WHERE l.product_id IS DISTINCT FROM (SELECT pr.product_id FROM mabna.product pr WHERE pr.source_key = l.product_source_key)",
    ];

    /// <summary>Upsert of a financial table by source_key; changed rows are updated, unchanged rows keep their copy.</summary>
    private static string UpsertFinancialSql(string table) => table switch
    {
        LogicalTables.PayableDocument => """
            WITH up AS (
                INSERT INTO mabna.payable_document
                    (source_key, vendor_source_key, doc_date, jalali_year, jalali_month, jalali_day,
                     doc_number, remaining_amount, cancelled, synced_at)
                SELECT k, vk, d::date, jy::smallint, jm::smallint, jd::smallint, n, r::numeric, c::boolean, @synced_at
                FROM unnest(@keys::text[], @vendors::text[], @dates::text[], @jys::text[], @jms::text[], @jds::text[],
                            @numbers::text[], @remainings::text[], @cancelled::text[])
                    AS x(k, vk, d, jy, jm, jd, n, r, c)
                ON CONFLICT (source_key) DO UPDATE
                    SET vendor_source_key = EXCLUDED.vendor_source_key,
                        doc_date = EXCLUDED.doc_date,
                        jalali_year = EXCLUDED.jalali_year,
                        jalali_month = EXCLUDED.jalali_month,
                        jalali_day = EXCLUDED.jalali_day,
                        doc_number = EXCLUDED.doc_number,
                        remaining_amount = EXCLUDED.remaining_amount,
                        cancelled = EXCLUDED.cancelled,
                        synced_at = EXCLUDED.synced_at
                    WHERE (mabna.payable_document.vendor_source_key, mabna.payable_document.doc_date,
                           mabna.payable_document.jalali_year, mabna.payable_document.jalali_month,
                           mabna.payable_document.jalali_day, mabna.payable_document.doc_number,
                           mabna.payable_document.remaining_amount, mabna.payable_document.cancelled)
                          IS DISTINCT FROM
                          (EXCLUDED.vendor_source_key, EXCLUDED.doc_date, EXCLUDED.jalali_year,
                           EXCLUDED.jalali_month, EXCLUDED.jalali_day, EXCLUDED.doc_number,
                           EXCLUDED.remaining_amount, EXCLUDED.cancelled)
                RETURNING (xmax = 0) AS inserted
            )
            SELECT count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up
            """,

        LogicalTables.PayableCheque => """
            WITH up AS (
                INSERT INTO mabna.payable_cheque
                    (source_key, vendor_source_key, issue_date, jalali_year, jalali_month, jalali_day,
                     reference, instrument_type, state, amount, remaining_amount, cleared_at, cancelled, synced_at)
                SELECT k, vk, d::date, jy::smallint, jm::smallint, jd::smallint, rf, it, st, a::numeric, r::numeric,
                       ca::date, c::boolean, @synced_at
                FROM unnest(@keys::text[], @vendors::text[], @dates::text[], @jys::text[], @jms::text[], @jds::text[],
                            @references::text[], @types::text[], @states::text[], @amounts::text[], @remainings::text[],
                            @cleared::text[], @cancelled::text[])
                    AS x(k, vk, d, jy, jm, jd, rf, it, st, a, r, ca, c)
                ON CONFLICT (source_key) DO UPDATE
                    SET vendor_source_key = EXCLUDED.vendor_source_key,
                        issue_date = EXCLUDED.issue_date,
                        jalali_year = EXCLUDED.jalali_year,
                        jalali_month = EXCLUDED.jalali_month,
                        jalali_day = EXCLUDED.jalali_day,
                        reference = EXCLUDED.reference,
                        instrument_type = EXCLUDED.instrument_type,
                        state = EXCLUDED.state,
                        amount = EXCLUDED.amount,
                        remaining_amount = EXCLUDED.remaining_amount,
                        cleared_at = EXCLUDED.cleared_at,
                        cancelled = EXCLUDED.cancelled,
                        synced_at = EXCLUDED.synced_at
                    WHERE (mabna.payable_cheque.vendor_source_key, mabna.payable_cheque.issue_date,
                           mabna.payable_cheque.jalali_year, mabna.payable_cheque.jalali_month,
                           mabna.payable_cheque.jalali_day, mabna.payable_cheque.reference,
                           mabna.payable_cheque.instrument_type, mabna.payable_cheque.state,
                           mabna.payable_cheque.amount, mabna.payable_cheque.remaining_amount,
                           mabna.payable_cheque.cleared_at, mabna.payable_cheque.cancelled)
                          IS DISTINCT FROM
                          (EXCLUDED.vendor_source_key, EXCLUDED.issue_date, EXCLUDED.jalali_year,
                           EXCLUDED.jalali_month, EXCLUDED.jalali_day, EXCLUDED.reference,
                           EXCLUDED.instrument_type, EXCLUDED.state, EXCLUDED.amount,
                           EXCLUDED.remaining_amount, EXCLUDED.cleared_at, EXCLUDED.cancelled)
                RETURNING (xmax = 0) AS inserted
            )
            SELECT count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up
            """,

        LogicalTables.VendorPayment => """
            WITH up AS (
                INSERT INTO mabna.vendor_payment
                    (source_key, vendor_source_key, paid_at, jalali_year, jalali_month, jalali_day,
                     reference, instrument_type, amount, instrument_source_key, cancelled, synced_at)
                SELECT k, vk, d::date, jy::smallint, jm::smallint, jd::smallint, rf, it, a::numeric, ik, c::boolean, @synced_at
                FROM unnest(@keys::text[], @vendors::text[], @dates::text[], @jys::text[], @jms::text[], @jds::text[],
                            @references::text[], @types::text[], @amounts::text[], @instruments::text[], @cancelled::text[])
                    AS x(k, vk, d, jy, jm, jd, rf, it, a, ik, c)
                ON CONFLICT (source_key) DO UPDATE
                    SET vendor_source_key = EXCLUDED.vendor_source_key,
                        paid_at = EXCLUDED.paid_at,
                        jalali_year = EXCLUDED.jalali_year,
                        jalali_month = EXCLUDED.jalali_month,
                        jalali_day = EXCLUDED.jalali_day,
                        reference = EXCLUDED.reference,
                        instrument_type = EXCLUDED.instrument_type,
                        amount = EXCLUDED.amount,
                        instrument_source_key = EXCLUDED.instrument_source_key,
                        cancelled = EXCLUDED.cancelled,
                        synced_at = EXCLUDED.synced_at
                    WHERE (mabna.vendor_payment.vendor_source_key, mabna.vendor_payment.paid_at,
                           mabna.vendor_payment.jalali_year, mabna.vendor_payment.jalali_month,
                           mabna.vendor_payment.jalali_day, mabna.vendor_payment.reference,
                           mabna.vendor_payment.instrument_type, mabna.vendor_payment.amount,
                           mabna.vendor_payment.instrument_source_key, mabna.vendor_payment.cancelled)
                          IS DISTINCT FROM
                          (EXCLUDED.vendor_source_key, EXCLUDED.paid_at, EXCLUDED.jalali_year,
                           EXCLUDED.jalali_month, EXCLUDED.jalali_day, EXCLUDED.reference,
                           EXCLUDED.instrument_type, EXCLUDED.amount, EXCLUDED.instrument_source_key,
                           EXCLUDED.cancelled)
                RETURNING (xmax = 0) AS inserted
            )
            SELECT count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up
            """,

        LogicalTables.PaymentAllocation => """
            WITH up AS (
                INSERT INTO mabna.payment_allocation
                    (source_key, instrument_source_key, vendor_source_key, amount, synced_at)
                SELECT k, ik, vk, a::numeric, @synced_at
                FROM unnest(@keys::text[], @instruments::text[], @vendors::text[], @amounts::text[]) AS x(k, ik, vk, a)
                ON CONFLICT (source_key) DO UPDATE
                    SET instrument_source_key = EXCLUDED.instrument_source_key,
                        vendor_source_key = EXCLUDED.vendor_source_key,
                        amount = EXCLUDED.amount,
                        synced_at = EXCLUDED.synced_at
                    WHERE (mabna.payment_allocation.instrument_source_key, mabna.payment_allocation.vendor_source_key,
                           mabna.payment_allocation.amount)
                          IS DISTINCT FROM
                          (EXCLUDED.instrument_source_key, EXCLUDED.vendor_source_key, EXCLUDED.amount)
                RETURNING (xmax = 0) AS inserted
            )
            SELECT count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up
            """,

        _ => throw new InvalidOperationException("unknown financial table " + table),
    };

    private const string UpsertVendorSql = """
        WITH up AS (
            INSERT INTO mabna.vendor (source_key, name_fa, is_active_source, code, synced_at)
            SELECT k, n, NULLIF(a, '')::boolean, NULLIF(c, ''), @synced_at
            FROM unnest(@keys::text[], @names::text[], @actives::text[], @codes::text[]) AS x(k, n, a, c)
            ON CONFLICT (source_key) DO UPDATE
                SET name_fa = EXCLUDED.name_fa,
                    is_active_source = EXCLUDED.is_active_source,
                    code = EXCLUDED.code,
                    synced_at = EXCLUDED.synced_at
                WHERE (mabna.vendor.name_fa, mabna.vendor.is_active_source, mabna.vendor.code)
                      IS DISTINCT FROM (EXCLUDED.name_fa, EXCLUDED.is_active_source, EXCLUDED.code)
            RETURNING (xmax = 0) AS inserted
        )
        SELECT count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up
        """;

    private const string UpsertProductSql = """
        WITH up AS (
            INSERT INTO mabna.product (source_key, name_fa, drug_group_key, synced_at)
            SELECT k, n, NULLIF(g, ''), @synced_at
            FROM unnest(@keys::text[], @names::text[], @groups::text[]) AS x(k, n, g)
            ON CONFLICT (source_key) DO UPDATE
                SET name_fa = EXCLUDED.name_fa,
                    drug_group_key = EXCLUDED.drug_group_key,
                    synced_at = EXCLUDED.synced_at
                WHERE (mabna.product.name_fa, mabna.product.drug_group_key)
                      IS DISTINCT FROM (EXCLUDED.name_fa, EXCLUDED.drug_group_key)
            RETURNING (xmax = 0) AS inserted
        )
        SELECT count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up
        """;

    private const string UpsertCategorySql = """
        WITH up AS (
            INSERT INTO mabna.product_category (source_key, name_fa, synced_at)
            SELECT k, n, @synced_at
            FROM unnest(@keys::text[], @names::text[]) AS x(k, n)
            ON CONFLICT (source_key) DO UPDATE
                SET name_fa = EXCLUDED.name_fa,
                    synced_at = EXCLUDED.synced_at
                WHERE mabna.product_category.name_fa IS DISTINCT FROM EXCLUDED.name_fa
            RETURNING (xmax = 0) AS inserted
        )
        SELECT count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up
        """;

    private const string DeleteCategorySql = """
        WITH gone AS (
            DELETE FROM mabna.product_category c
            WHERE NOT EXISTS (SELECT 1 FROM stage_category s WHERE s.source_key = c.source_key)
            RETURNING 1)
        SELECT count(*) FROM gone
        """;

    private const string DetachVendorSql = """
        UPDATE mabna.purchase_document SET vendor_id = NULL
        WHERE vendor_id IN (SELECT v.vendor_id FROM mabna.vendor v
                            WHERE NOT EXISTS (SELECT 1 FROM stage_vendor s WHERE s.source_key = v.source_key))
        """;

    // The payables twins of DetachVendorSql: same absent-from-stage_vendor vendor set as DeleteVendorSql.
    private const string DetachVendorPayableDocumentsSql = """
        UPDATE mabna.payable_document SET vendor_id = NULL
        WHERE vendor_id IN (SELECT v.vendor_id FROM mabna.vendor v
                            WHERE NOT EXISTS (SELECT 1 FROM stage_vendor s WHERE s.source_key = v.source_key))
        """;

    private const string DetachVendorPayableChequesSql = """
        UPDATE mabna.payable_cheque SET vendor_id = NULL
        WHERE vendor_id IN (SELECT v.vendor_id FROM mabna.vendor v
                            WHERE NOT EXISTS (SELECT 1 FROM stage_vendor s WHERE s.source_key = v.source_key))
        """;

    private const string DetachVendorPaymentsSql = """
        UPDATE mabna.vendor_payment SET vendor_id = NULL
        WHERE vendor_id IN (SELECT v.vendor_id FROM mabna.vendor v
                            WHERE NOT EXISTS (SELECT 1 FROM stage_vendor s WHERE s.source_key = v.source_key))
        """;

    private const string DeleteVendorSql = """
        WITH gone AS (
            DELETE FROM mabna.vendor v
            WHERE NOT EXISTS (SELECT 1 FROM stage_vendor s WHERE s.source_key = v.source_key)
            RETURNING 1)
        SELECT count(*) FROM gone
        """;

    private const string DetachProductSql = """
        UPDATE mabna.purchase_line SET product_id = NULL
        WHERE product_id IN (SELECT p.product_id FROM mabna.product p
                             WHERE NOT EXISTS (SELECT 1 FROM stage_product s WHERE s.source_key = p.source_key))
        """;

    /// <summary>
    /// Phase 8 (pr-review C1): the sales_line twin of <see cref="DetachProductSql"/> — the same
    /// absent-from-stage_product product set, so the product delete below cannot fail on
    /// sales_line_product_id_fkey. Detached lines keep product_source_key and are re-linked by
    /// RelinkAsync (or count under «نامشخص», sales-line-unknown-product) on the same run.
    /// </summary>
    private const string DetachSalesLineProductSql = """
        UPDATE mabna.sales_line SET product_id = NULL
        WHERE product_id IN (SELECT p.product_id FROM mabna.product p
                             WHERE NOT EXISTS (SELECT 1 FROM stage_product s WHERE s.source_key = p.source_key))
        """;

    /// <summary>The sales_return_line twin of <see cref="DetachSalesLineProductSql"/> for the same product delete set.</summary>
    private const string DetachSalesReturnLineProductSql = """
        UPDATE mabna.sales_return_line SET product_id = NULL
        WHERE product_id IN (SELECT p.product_id FROM mabna.product p
                             WHERE NOT EXISTS (SELECT 1 FROM stage_product s WHERE s.source_key = p.source_key))
        """;

    private const string DeleteProductSql = """
        WITH gone AS (
            DELETE FROM mabna.product p
            WHERE NOT EXISTS (SELECT 1 FROM stage_product s WHERE s.source_key = p.source_key)
            RETURNING 1)
        SELECT count(*) FROM gone
        """;

    private const string UpsertDocumentSql = """
        WITH up AS (
            INSERT INTO mabna.purchase_document
                (source_key, doc_type, doc_number, vendor_source_key, doc_date, jalali_year, jalali_month, jalali_day, cancelled, doc_discount, synced_at)
            SELECT k, t, n, vk, d::date, jy::smallint, jm::smallint, jd::smallint, c::boolean, dd::numeric, @synced_at
            FROM unnest(@keys::text[], @types::text[], @numbers::text[], @vendors::text[], @dates::text[],
                        @jys::text[], @jms::text[], @jds::text[], @cancelled::text[], @discounts::text[])
                AS x(k, t, n, vk, d, jy, jm, jd, c, dd)
            ON CONFLICT (doc_type, source_key) DO UPDATE
                SET doc_number = EXCLUDED.doc_number,
                    vendor_source_key = EXCLUDED.vendor_source_key,
                    doc_date = EXCLUDED.doc_date,
                    jalali_year = EXCLUDED.jalali_year,
                    jalali_month = EXCLUDED.jalali_month,
                    jalali_day = EXCLUDED.jalali_day,
                    cancelled = EXCLUDED.cancelled,
                    doc_discount = EXCLUDED.doc_discount,
                    synced_at = EXCLUDED.synced_at
                WHERE (mabna.purchase_document.doc_number, mabna.purchase_document.vendor_source_key,
                       mabna.purchase_document.doc_date, mabna.purchase_document.jalali_year,
                       mabna.purchase_document.jalali_month, mabna.purchase_document.jalali_day,
                       mabna.purchase_document.cancelled, mabna.purchase_document.doc_discount)
                      IS DISTINCT FROM
                      (EXCLUDED.doc_number, EXCLUDED.vendor_source_key, EXCLUDED.doc_date, EXCLUDED.jalali_year,
                       EXCLUDED.jalali_month, EXCLUDED.jalali_day, EXCLUDED.cancelled, EXCLUDED.doc_discount)
            RETURNING (xmax = 0) AS inserted
        )
        SELECT count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up
        """;

    // Each header delete returns (documents deleted, purchase lines removed by ON DELETE CASCADE). The
    // line count is read in the same statement: foreign-key cascades run after the statement, so the
    // lines of the deleted documents are still visible to the sub-select (T106, FR-009).

    /// <summary>Deletes the documents of one type that the run did not stage (lines follow by ON DELETE CASCADE).</summary>
    private const string DeleteUnseenDocumentsSql = """
        WITH gone AS (
            DELETE FROM mabna.purchase_document p
            WHERE p.doc_type = @doc_type
              AND NOT EXISTS (SELECT 1 FROM stage_document s WHERE s.doc_type = p.doc_type AND s.source_key = p.source_key)
            RETURNING p.document_id)
        SELECT (SELECT count(*) FROM gone),
               (SELECT count(*) FROM mabna.purchase_line l WHERE l.document_id IN (SELECT g.document_id FROM gone g))
        """;

    private const string DeleteRejectedDocumentsSql = """
        WITH gone AS (
            DELETE FROM mabna.purchase_document p
            WHERE p.doc_type = @doc_type
              AND p.source_key = ANY(@keys::text[])
            RETURNING p.document_id)
        SELECT (SELECT count(*) FROM gone),
               (SELECT count(*) FROM mabna.purchase_line l WHERE l.document_id IN (SELECT g.document_id FROM gone g))
        """;

    private const string UpsertLineSql = """
        WITH up AS (
            INSERT INTO mabna.purchase_line
                (document_id, source_key, product_source_key, quantity, gross_amount, line_discount, vat_amount)
            SELECT d::bigint, k, pk, q::numeric, g::numeric, ld::numeric, v::numeric
            FROM unnest(@docs::text[], @keys::text[], @products::text[], @quantities::text[], @grosses::text[],
                        @discounts::text[], @vats::text[])
                AS x(d, k, pk, q, g, ld, v)
            ON CONFLICT (document_id, source_key) DO UPDATE
                SET product_source_key = EXCLUDED.product_source_key,
                    quantity = EXCLUDED.quantity,
                    gross_amount = EXCLUDED.gross_amount,
                    line_discount = EXCLUDED.line_discount,
                    vat_amount = EXCLUDED.vat_amount
                WHERE (mabna.purchase_line.product_source_key, mabna.purchase_line.quantity,
                       mabna.purchase_line.gross_amount, mabna.purchase_line.line_discount, mabna.purchase_line.vat_amount)
                      IS DISTINCT FROM
                      (EXCLUDED.product_source_key, EXCLUDED.quantity, EXCLUDED.gross_amount,
                       EXCLUDED.line_discount, EXCLUDED.vat_amount)
            RETURNING (xmax = 0) AS inserted
        )
        SELECT count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up
        """;

    private const string DeleteUnseenLinesSql = """
        WITH gone AS (
            DELETE FROM mabna.purchase_line l
            WHERE NOT EXISTS (SELECT 1 FROM stage_line s WHERE s.document_id = l.document_id AND s.source_key = l.source_key)
            RETURNING 1)
        SELECT count(*) FROM gone
        """;

    private const string RelinkVendorSql = """
        UPDATE mabna.purchase_document d
        SET vendor_id = (SELECT v.vendor_id FROM mabna.vendor v WHERE v.source_key = d.vendor_source_key)
        WHERE d.vendor_id IS DISTINCT FROM (SELECT v.vendor_id FROM mabna.vendor v WHERE v.source_key = d.vendor_source_key)
        """;

    private const string RelinkProductSql = """
        UPDATE mabna.purchase_line l
        SET product_id = (SELECT p.product_id FROM mabna.product p WHERE p.source_key = l.product_source_key)
        WHERE l.product_id IS DISTINCT FROM (SELECT p.product_id FROM mabna.product p WHERE p.source_key = l.product_source_key)
        """;

    private const string SaveSourceRecordSql = """
        INSERT INTO source_record (source_system, table_logical, strategy, watermark, last_full_load_at, recorded_at)
        VALUES (@system, @table, @strategy, @watermark::text, @last_full::timestamptz, @recorded_at)
        ON CONFLICT (source_system, table_logical) DO UPDATE
            SET strategy = EXCLUDED.strategy,
                watermark = EXCLUDED.watermark,
                last_full_load_at = COALESCE(EXCLUDED.last_full_load_at, source_record.last_full_load_at),
                recorded_at = EXCLUDED.recorded_at
        """;
}
