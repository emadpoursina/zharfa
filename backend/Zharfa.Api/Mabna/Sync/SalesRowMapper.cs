namespace Zharfa.Api.Mabna.Sync;

using System;
using System.Globalization;
using Zharfa.Api.Analytics;

/// <summary>Pharmacy or sales representative master row.</summary>
public sealed record SalesMasterRecord(
    string SourceKey,
    string NameFa,
    string? Code = null,
    bool? IsActiveSource = null);

/// <summary>Sales invoice/return header. <paramref name="DocType"/> is invoice|return from the entity.</summary>
public sealed record SalesDocumentRecord(
    string SourceKey,
    string DocType,
    string? DocNumber,
    string? PharmacySourceKey,
    string? RepresentativeSourceKey,
    DateOnly DocumentDate,
    int JalaliYear,
    int JalaliMonth,
    int JalaliDay,
    bool Cancelled,
    decimal DocDiscount);

/// <summary>Sales line. <paramref name="DocumentSourceKey"/> links to the header's source key.</summary>
public sealed record SalesLineRecord(
    string DocumentSourceKey,
    string SourceKey,
    string? ProductSourceKey,
    decimal? Quantity,
    decimal GrossAmount,
    decimal LineDiscount,
    decimal? VatAmount);

/// <summary>Receivable document row (synced and quality-checked only; no Phase 8 figure reads it).</summary>
public sealed record ReceivableDocumentRecord(
    string SourceKey,
    string? DocNumber,
    string? PharmacySourceKey,
    DateOnly DocumentDate,
    int JalaliYear,
    int JalaliMonth,
    int JalaliDay,
    decimal? Amount,
    bool Cancelled);

/// <summary>
/// Receivable cheque row. Issue date parts are null when the source has no issue date;
/// instrument type and state are stored for later phases, never used by a Phase 8 formula.
/// </summary>
public sealed record ReceivableChequeRecord(
    string SourceKey,
    string? PharmacySourceKey,
    DateOnly? IssueDate,
    int? JalaliYear,
    int? JalaliMonth,
    int? JalaliDay,
    DateOnly? DueDate,
    decimal? Amount,
    string? InstrumentType,
    string? State,
    bool Cancelled);

/// <summary>
/// Maps source rows of the seven Release 2 entities to synced records (data-model.md §1 ingestion
/// rules). Pure: no I/O. Amounts stay <see cref="decimal"/> (never floating point); names go through
/// <see cref="PersianText"/>; dates through <see cref="SourceDateParser"/>; signs through the map's
/// amountSign. Invalid rows are rejected with a reason code (never thrown) and the reason carries no
/// source values. Document discount is 0 and VAT null when unmapped; the representative link is stored
/// but no Phase 8 figure computes on it.
/// </summary>
public sealed class SalesRowMapper(SalesMapping mapping)
{
    public const string KeyMissing = "key-missing";
    public const string DateInvalid = "date-invalid";
    public const string AmountInvalid = "amount-invalid";
    public const string AmountNegative = "amount-negative";
    public const string DiscountNegative = "discount-negative";
    public const string QuantityInvalid = "quantity-invalid";
    public const string VatInvalid = "vat-invalid";
    public const string DocumentKeyMissing = "document-key-missing";
    public const string DiscountExceedsGross = "discount-exceeds-gross";

    private readonly SalesMapping _mapping = mapping ?? throw new ArgumentNullException(nameof(mapping));

    public MappedRow<SalesMasterRecord> MapPharmacy(SourceRow row)
    {
        var mapped = MapMaster(row, _mapping.Pharmacy!);
        if (mapped.Record is null || _mapping.Pharmacy!.Code is null)
        {
            return mapped;
        }

        var code = PersianText.Normalize(PurchaseRowMapper.TextOrNull(row.Get(_mapping.Pharmacy.Code)));
        return new MappedRow<SalesMasterRecord>(mapped.Record with { Code = code }, null, mapped.Warning);
    }

    public MappedRow<SalesMasterRecord> MapRepresentative(SourceRow row)
    {
        var source = _mapping.SalesRepresentative!;
        var key = PurchaseRowMapper.KeyOf(row, source.KeyColumns);
        if (key is null)
        {
            return Reject<SalesMasterRecord>(KeyMissing);
        }

        var name = PersianText.NormalizeName(source.Name is null ? null : PurchaseRowMapper.TextOf(row.Get(source.Name)));
        return new MappedRow<SalesMasterRecord>(new SalesMasterRecord(key, name));
    }

    public MappedRow<SalesDocumentRecord> MapInvoice(SourceRow row) =>
        MapDocument(row, SalesMapping.InvoiceDocType, _mapping.SalesInvoice!);

    public MappedRow<SalesDocumentRecord> MapReturn(SourceRow row) =>
        MapDocument(row, SalesMapping.ReturnType, _mapping.SalesReturn!);

    public MappedRow<SalesLineRecord> MapLine(SourceRow row)
    {
        var line = _mapping.SalesLine!;
        var key = PurchaseRowMapper.KeyOf(row, line.KeyColumns);
        if (key is null)
        {
            return Reject<SalesLineRecord>(KeyMissing);
        }

        var documentKey = PurchaseRowMapper.KeyOf(row, line.DocumentKey);
        if (documentKey is null)
        {
            return Reject<SalesLineRecord>(DocumentKeyMissing);
        }

        if (!PurchaseRowMapper.TryProduct(row, line.Gross, out var gross))
        {
            return Reject<SalesLineRecord>(AmountInvalid);
        }

        gross = PurchaseRowMapper.ApplySign(gross, line.GrossSign);
        if (gross < 0)
        {
            return Reject<SalesLineRecord>(AmountNegative);
        }

        decimal lineDiscount = 0;
        if (line.LineDiscount is not null && row.Get(line.LineDiscount) is { } rawDiscount)
        {
            if (!PurchaseRowMapper.TryDecimal(rawDiscount, out lineDiscount))
            {
                return Reject<SalesLineRecord>(AmountInvalid);
            }

            if (lineDiscount < 0)
            {
                return Reject<SalesLineRecord>(DiscountNegative);
            }
        }

        decimal? quantity = null;
        if (line.Quantity is not null && row.Get(line.Quantity) is { } rawQuantity)
        {
            if (!PurchaseRowMapper.TryDecimal(rawQuantity, out var parsedQuantity))
            {
                return Reject<SalesLineRecord>(QuantityInvalid);
            }

            quantity = parsedQuantity;
        }

        decimal? vat = null;
        if (line.Vat is not null && row.Get(line.Vat) is { } rawVat)
        {
            if (!PurchaseRowMapper.TryDecimal(rawVat, out var parsedVat))
            {
                return Reject<SalesLineRecord>(VatInvalid);
            }

            vat = parsedVat;
        }

        string? productKey = line.ProductKey is null ? null : PurchaseRowMapper.KeyText(row.Get(line.ProductKey));
        var record = new SalesLineRecord(documentKey, key, productKey, quantity, gross, lineDiscount, vat);
        return new MappedRow<SalesLineRecord>(record, null, gross < lineDiscount ? DiscountExceedsGross : null);
    }

    public MappedRow<ReceivableDocumentRecord> MapReceivableDocument(SourceRow row)
    {
        var source = _mapping.ReceivableDocument!;
        var key = PurchaseRowMapper.KeyOf(row, source.KeyColumns);
        if (key is null)
        {
            return Reject<ReceivableDocumentRecord>(KeyMissing);
        }

        if (!SourceDateParser.TryParse(DateText(row.Get(source.DateColumn)), source.DateFormat, out var date))
        {
            return Reject<ReceivableDocumentRecord>(DateInvalid);
        }

        decimal? amount = null;
        if (source.Amount is not null && row.Get(source.Amount) is { } rawAmount)
        {
            if (!PurchaseRowMapper.TryDecimal(rawAmount, out var parsed))
            {
                return Reject<ReceivableDocumentRecord>(AmountInvalid);
            }

            amount = PurchaseRowMapper.ApplySign(parsed, source.AmountSign);
        }

        var cancelled = source.CancelledColumn is not null &&
                        PurchaseRowMapper.ValueEquals(row.Get(source.CancelledColumn), source.CancelledValue);

        return new MappedRow<ReceivableDocumentRecord>(new ReceivableDocumentRecord(
            key,
            source.Number is null ? null : PurchaseRowMapper.TextOrNull(row.Get(source.Number)),
            source.PharmacyKey is null ? null : PurchaseRowMapper.KeyText(row.Get(source.PharmacyKey)),
            date.Gregorian,
            date.JalaliYear,
            date.JalaliMonth,
            date.JalaliDay,
            amount,
            cancelled));
    }

    public MappedRow<ReceivableChequeRecord> MapReceivableCheque(SourceRow row)
    {
        var source = _mapping.ReceivableCheque!;
        var key = PurchaseRowMapper.KeyOf(row, source.KeyColumns);
        if (key is null)
        {
            return Reject<ReceivableChequeRecord>(KeyMissing);
        }

        // The issue date is nullable in the copy: a cheque without a parseable issue date keeps
        // NULL dates and Jalali parts rather than rejecting the row (it is still quality-checkable).
        DateOnly? issueDate = null;
        int? jalaliYear = null;
        int? jalaliMonth = null;
        int? jalaliDay = null;
        if (source.IssueDateColumn is not null && DateText(row.Get(source.IssueDateColumn)) is { } issueText &&
            SourceDateParser.TryParse(issueText, source.IssueDateFormat, out var issue))
        {
            issueDate = issue.Gregorian;
            jalaliYear = issue.JalaliYear;
            jalaliMonth = issue.JalaliMonth;
            jalaliDay = issue.JalaliDay;
        }

        DateOnly? dueDate = null;
        if (source.DueDateColumn is not null && DateText(row.Get(source.DueDateColumn)) is { } dueText &&
            SourceDateParser.TryParse(dueText, source.DueDateFormat, out var due))
        {
            dueDate = due.Gregorian;
        }

        decimal? amount = null;
        if (source.Amount is not null && row.Get(source.Amount) is { } rawAmount)
        {
            if (!PurchaseRowMapper.TryDecimal(rawAmount, out var parsed))
            {
                return Reject<ReceivableChequeRecord>(AmountInvalid);
            }

            amount = PurchaseRowMapper.ApplySign(parsed, source.AmountSign);
        }

        var cancelled = source.CancelledColumn is not null &&
                        PurchaseRowMapper.ValueEquals(row.Get(source.CancelledColumn), source.CancelledValue);

        return new MappedRow<ReceivableChequeRecord>(new ReceivableChequeRecord(
            key,
            source.PharmacyKey is null ? null : PurchaseRowMapper.KeyText(row.Get(source.PharmacyKey)),
            issueDate,
            jalaliYear,
            jalaliMonth,
            jalaliDay,
            dueDate,
            amount,
            source.InstrumentType is null ? null : PurchaseRowMapper.TextOrNull(row.Get(source.InstrumentType)),
            source.State is null ? null : PurchaseRowMapper.TextOrNull(row.Get(source.State)),
            cancelled));
    }

    private MappedRow<SalesMasterRecord> MapMaster(SourceRow row, SalesMasterSource source)
    {
        var key = PurchaseRowMapper.KeyOf(row, source.KeyColumns);
        if (key is null)
        {
            return Reject<SalesMasterRecord>(KeyMissing);
        }

        var name = PersianText.NormalizeName(source.Name is null ? null : PurchaseRowMapper.TextOf(row.Get(source.Name)));
        bool? active = null;
        if (source.Active is not null && TryBool(row.Get(source.Active), out var flag))
        {
            active = flag;
        }

        return new MappedRow<SalesMasterRecord>(new SalesMasterRecord(key, name, IsActiveSource: active));
    }

    private MappedRow<SalesDocumentRecord> MapDocument(SourceRow row, string docType, SalesDocumentSource source)
    {
        var key = PurchaseRowMapper.KeyOf(row, source.KeyColumns);
        if (key is null)
        {
            return Reject<SalesDocumentRecord>(KeyMissing);
        }

        if (!SourceDateParser.TryParse(DateText(row.Get(source.DateColumn)), source.DateFormat, out var date))
        {
            return Reject<SalesDocumentRecord>(DateInvalid);
        }

        decimal discount = 0;
        if (source.DocDiscount is not null && row.Get(source.DocDiscount) is { } rawDiscount)
        {
            if (!PurchaseRowMapper.TryDecimal(rawDiscount, out discount))
            {
                return Reject<SalesDocumentRecord>(AmountInvalid);
            }

            if (discount < 0)
            {
                return Reject<SalesDocumentRecord>(DiscountNegative);
            }
        }

        var cancelled = source.CancelledColumn is not null &&
                        PurchaseRowMapper.ValueEquals(row.Get(source.CancelledColumn), source.CancelledValue);

        return new MappedRow<SalesDocumentRecord>(new SalesDocumentRecord(
            key,
            docType,
            source.Number is null ? null : PurchaseRowMapper.TextOrNull(row.Get(source.Number)),
            source.PharmacyKey is null ? null : PurchaseRowMapper.KeyText(row.Get(source.PharmacyKey)),
            source.RepresentativeKey is null ? null : PurchaseRowMapper.KeyText(row.Get(source.RepresentativeKey)),
            date.Gregorian,
            date.JalaliYear,
            date.JalaliMonth,
            date.JalaliDay,
            cancelled,
            discount));
    }

    private static MappedRow<T> Reject<T>(string reason) where T : class => new(null, reason);

    /// <summary>Date text for <see cref="SourceDateParser"/>: DateTime as yyyy-MM-dd, other values as their text.</summary>
    private static string? DateText(object? value) => value is null ? null : PurchaseRowMapper.TextOf(value).Trim();

    private static bool TryBool(object? value, out bool result)
    {
        result = false;
        switch (value)
        {
            case bool b:
                result = b;
                return true;
            case string s when s.Trim() is "1" or "true" or "True" or "TRUE":
                result = true;
                return true;
            case string s when s.Trim() is "0" or "false" or "False" or "FALSE":
                return true;
            default:
                if (PurchaseRowMapper.TryDecimal(value, out var number) && number is 0 or 1)
                {
                    result = number == 1;
                    return true;
                }

                return false;
        }
    }
}
