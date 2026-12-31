namespace Zharfa.Api.Mabna.Sync;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Zharfa.Api.Mabna;

/// <summary>
/// The deterministic per-table fully-read signature of the sales copy (spec 011 T048–T050).
/// A signature records what one sales table was last FULLY read with: its object, applied filters
/// (column/op/value), cancelled rule, date format, amount sign/combination and a logical-item →
/// resolved source-column(s) map containing only items usable in that data mode at the time.
/// Serialization is canonical (object keys sorted ordinal, filter array sorted, optional items
/// absent rather than null) so an unchanged map never looks changed.
/// The signature holds source column names; callers must never expose it through an API response,
/// log or error message.
/// </summary>
public static class SalesCopySignatures
{
    private static readonly string[] SalesTables =
    [
        LogicalTables.Pharmacy,
        LogicalTables.SalesRepresentative,
        LogicalTables.SalesInvoice,
        LogicalTables.SalesReturn,
        LogicalTables.SalesLine,
        LogicalTables.SalesReturnLine,
    ];

    /// <summary>All sales tables, in sync order.</summary>
    public static IReadOnlyList<string> Tables => SalesTables;

    /// <summary>Builds the current per-table signatures for every mapped sales entity.</summary>
    public static IReadOnlyDictionary<string, string> Build(SalesMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);

        if (mapping.Pharmacy is { } pharmacy)
        {
            result[LogicalTables.Pharmacy] = CanonicalJson(MasterSignature(pharmacy));
        }

        if (mapping.SalesRepresentative is { } representative)
        {
            result[LogicalTables.SalesRepresentative] = CanonicalJson(MasterSignature(representative));
        }

        if (mapping.SalesInvoice is { } invoice)
        {
            result[LogicalTables.SalesInvoice] = CanonicalJson(DocumentSignature(invoice));
        }

        if (mapping.SalesReturn is { } salesReturn)
        {
            result[LogicalTables.SalesReturn] = CanonicalJson(DocumentSignature(salesReturn));
        }

        if (mapping.SalesLine is { } line)
        {
            result[LogicalTables.SalesLine] = CanonicalJson(LineSignature(
                line.Object, line.Key, line.KeyColumns, line.DocumentKey, line.ProductKey,
                line.Quantity, line.Gross, line.GrossSign, line.LineDiscount));
        }

        if (mapping.SalesReturnLine is { } returnLine)
        {
            result[LogicalTables.SalesReturnLine] = CanonicalJson(LineSignature(
                returnLine.Object, returnLine.Key, returnLine.KeyColumns, returnLine.DocumentKey,
                returnLine.ProductKey, returnLine.Quantity, returnLine.Gross, returnLine.GrossSign,
                returnLine.LineDiscount));
        }

        return result;
    }

    /// <summary>
    /// Returns the saved signatures after one successful sync: a table that is not in the current
    /// mapping (not read in this run because its entity is absent or unusable) loses its saved
    /// signature; a mapped table read incrementally keeps its saved value; a mapped table fully
    /// read in this run gets the current signature. The result is written in the sync transaction
    /// on every successful sync, including when no table was fully read.
    /// </summary>
    public static IReadOnlyDictionary<string, string> UpdateAfterFullReads(
        IReadOnlyDictionary<string, string>? saved,
        SalesMapping mapping,
        IEnumerable<string> fullyReadTables)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(fullyReadTables);

        var current = Build(mapping);
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (saved is not null)
        {
            foreach (var pair in CanonicalizeSignatures(saved))
            {
                // A sales table whose entity is unusable/unmapped at this moment is not read in
                // this run, so its old saved signature must not survive.
                if (current.ContainsKey(pair.Key))
                {
                    result[pair.Key] = pair.Value;
                }
            }
        }

        foreach (var table in fullyReadTables.Distinct(StringComparer.Ordinal))
        {
            if (current.TryGetValue(table, out var signature))
            {
                result[table] = signature;
            }
        }

        return result;
    }

    /// <summary>Canonicalizes a saved map of signatures (used when reading the jsonb column).</summary>
    public static IReadOnlyDictionary<string, string> CanonicalizeSignatures(
        IReadOnlyDictionary<string, string> signatures)
    {
        ArgumentNullException.ThrowIfNull(signatures);
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in signatures)
        {
            if (string.IsNullOrWhiteSpace(pair.Value))
            {
                continue;
            }

            result[pair.Key] = CanonicalizeSignature(pair.Value) ?? pair.Value;
        }

        return result;
    }

    /// <summary>
    /// Parses the stored <c>mabna.sales_copy_format.signatures</c> jsonb object into canonical
    /// per-table signature strings. Missing/invalid JSON reads as no saved signatures (never read).
    /// Never includes the stored text in an exception or message.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ParseSaved(string? json)
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(json))
        {
            return result;
        }

        try
        {
            if (JsonNode.Parse(json) is not JsonObject root)
            {
                return result;
            }

            foreach (var pair in root)
            {
                if (pair.Value is null)
                {
                    continue;
                }

                result[pair.Key] = CanonicalJson(pair.Value);
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            return new SortedDictionary<string, string>(StringComparer.Ordinal);
        }

        return result;
    }

    /// <summary>Serializes the signature map as one canonical jsonb object value.</summary>
    public static string SerializeForStorage(IReadOnlyDictionary<string, string> signatures)
    {
        ArgumentNullException.ThrowIfNull(signatures);
        var root = new JsonObject();
        foreach (var pair in signatures.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var canonical = CanonicalizeSignature(pair.Value);
            if (canonical is null)
            {
                continue;
            }

            root[pair.Key] = JsonNode.Parse(canonical);
        }

        return CanonicalJson(root);
    }

    /// <summary>Canonicalizes one signature string; null when the text is not valid JSON.</summary>
    public static string? CanonicalizeSignature(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var node = JsonNode.Parse(json);
            return node is null ? null : CanonicalJson(node);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>True when two signatures are canonically equal (false when either is missing/invalid).</summary>
    public static bool Equal(string? current, string? saved)
    {
        var a = current is null ? null : CanonicalizeSignature(current);
        var b = saved is null ? null : CanonicalizeSignature(saved);
        return a is not null && b is not null && string.Equals(a, b, StringComparison.Ordinal);
    }

    /// <summary>
    /// True when every slot of the saved signature matches the current signature. Slots are
    /// dot-separated property paths (e.g. <c>items.tax</c>, <c>filters</c>, <c>object</c>).
    /// A slot present on only one side, or present with a different value, does not match.
    /// </summary>
    public static bool MatchesAll(string? current, string? saved, params string[] slots)
    {
        if (current is null || saved is null)
        {
            return false;
        }

        JsonNode? currentRoot;
        JsonNode? savedRoot;
        try
        {
            currentRoot = JsonNode.Parse(current);
            savedRoot = JsonNode.Parse(saved);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            return false;
        }

        if (currentRoot is null || savedRoot is null)
        {
            return false;
        }

        foreach (var slot in slots)
        {
            var currentSlot = ReadSlot(currentRoot, slot);
            var savedSlot = ReadSlot(savedRoot, slot);
            if (currentSlot.Found != savedSlot.Found)
            {
                return false;
            }

            if (currentSlot.Found && !string.Equals(currentSlot.Canonical, savedSlot.Canonical, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static JsonObject MasterSignature(SalesMasterSource source)
    {
        var items = new JsonObject();
        AddColumns(items, "key", source.KeyColumns);
        AddColumns(items, "pageColumn", [source.Key]);
        AddColumn(items, "name", source.Name);
        AddColumn(items, "code", source.Code);
        AddColumn(items, "active", source.Active);
        AddColumn(items, "type", source.Type);

        return new JsonObject
        {
            ["object"] = source.Object,
            ["filters"] = FiltersSignature(source.Filters),
            ["items"] = items,
        };
    }

    private static JsonObject DocumentSignature(SalesDocumentSource source)
    {
        var items = new JsonObject();
        AddColumns(items, "key", source.KeyColumns);
        AddColumns(items, "pageColumn", [source.Key]);
        AddColumn(items, "date", source.DateColumn);
        AddColumn(items, "number", source.Number);
        AddColumn(items, "pharmacyKey", source.PharmacyKey);
        AddColumn(items, "representativeKey", source.RepresentativeKey);
        AddColumn(items, "docDiscount", source.DocDiscount);
        AddColumn(items, "tax", source.Tax);

        var cancelled = source.CancelledColumn is null
            ? new JsonObject { ["rule"] = "none" }
            : new JsonObject
            {
                ["rule"] = "column",
                ["column"] = source.CancelledColumn,
                ["value"] = ScalarNode(source.CancelledValue),
            };

        return new JsonObject
        {
            ["object"] = source.Object,
            ["filters"] = FiltersSignature(source.Filters),
            ["cancelled"] = cancelled,
            ["dateFormat"] = source.DateFormat,
            ["items"] = items,
        };
    }

    private static JsonObject LineSignature(
        string sourceObject,
        string pageColumn,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> documentKey,
        string? productKey,
        string? quantity,
        IReadOnlyList<string> gross,
        string amountSign,
        string? lineDiscount)
    {
        var items = new JsonObject();
        AddColumns(items, "key", keyColumns);
        AddColumns(items, "pageColumn", [pageColumn]);
        AddColumns(items, "documentKey", documentKey);
        AddColumn(items, "productKey", productKey);
        AddColumn(items, "quantity", quantity);
        AddColumns(items, "grossAmount", gross);
        AddColumn(items, "lineDiscount", lineDiscount);

        return new JsonObject
        {
            ["object"] = sourceObject,
            ["filters"] = new JsonArray(),
            ["amountSign"] = amountSign,
            ["items"] = items,
        };
    }

    private static JsonArray FiltersSignature(IReadOnlyList<MabnaFilter> filters)
    {
        var nodes = filters
            .Select(filter => (JsonNode)new JsonObject
            {
                ["column"] = filter.Column,
                ["op"] = filter.Op.ToString(),
                ["value"] = ScalarNode(filter.Value),
            })
            .OrderBy(node => CanonicalJson(node), StringComparer.Ordinal)
            .ToArray();
        return new JsonArray(nodes);
    }

    private static void AddColumns(JsonObject items, string item, IReadOnlyList<string> columns)
    {
        if (columns.Count == 0)
        {
            return;
        }

        var array = new JsonArray();
        foreach (var column in columns)
        {
            array.Add(column);
        }

        items[item] = array;
    }

    private static void AddColumn(JsonObject items, string item, string? column)
    {
        if (!string.IsNullOrWhiteSpace(column))
        {
            items[item] = new JsonArray(column);
        }
    }

    private static JsonNode? ScalarNode(object? value) => value switch
    {
        null => null,
        string text => JsonValue.Create(text),
        decimal number => JsonValue.Create(number),
        long number => JsonValue.Create(number),
        int number => JsonValue.Create(number),
        double number => JsonValue.Create(number),
        bool flag => JsonValue.Create(flag),
        _ => JsonValue.Create(Convert.ToString(value, CultureInfo.InvariantCulture)),
    };

    private static (bool Found, string? Canonical) ReadSlot(JsonNode root, string slot)
    {
        JsonNode? current = root;
        foreach (var part in slot.Split('.'))
        {
            if (current is not JsonObject obj || !obj.TryGetPropertyValue(part, out var next))
            {
                return (false, null);
            }

            current = next;
        }

        return (true, current is null ? "null" : CanonicalJson(current));
    }

    /// <summary>
    /// Canonical JSON writer: object keys sorted ordinal, arrays kept in their explicit order,
    /// numbers in invariant text without trailing decimal zeros, strings through the JSON encoder.
    /// </summary>
    public static string CanonicalJson(JsonNode? node)
    {
        var builder = new StringBuilder();
        WriteCanonical(node, builder);
        return builder.ToString();
    }

    private static void WriteCanonical(JsonNode? node, StringBuilder builder)
    {
        switch (node)
        {
            case null:
                builder.Append("null");
                break;

            case JsonObject obj:
                builder.Append('{');
                var firstProperty = true;
                foreach (var property in obj.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    if (!firstProperty)
                    {
                        builder.Append(',');
                    }

                    firstProperty = false;
                    builder.Append(JsonSerializer.Serialize(property.Key));
                    builder.Append(':');
                    WriteCanonical(property.Value, builder);
                }

                builder.Append('}');
                break;

            case JsonArray array:
                builder.Append('[');
                for (var i = 0; i < array.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(',');
                    }

                    WriteCanonical(array[i], builder);
                }

                builder.Append(']');
                break;

            case JsonValue value:
                WriteValue(value, builder);
                break;

            default:
                builder.Append(node.ToJsonString());
                break;
        }
    }

    private static void WriteValue(JsonValue value, StringBuilder builder)
    {
        if (value.TryGetValue<string>(out var text) && text is not null)
        {
            builder.Append(JsonSerializer.Serialize(text));
            return;
        }

        if (value.TryGetValue<bool>(out var flag))
        {
            builder.Append(flag ? "true" : "false");
            return;
        }

        if (value.TryGetValue<decimal>(out var decimalNumber))
        {
            builder.Append(DecimalText(decimalNumber));
            return;
        }

        if (value.TryGetValue<long>(out var longNumber))
        {
            builder.Append(longNumber.ToString(CultureInfo.InvariantCulture));
            return;
        }

        if (value.TryGetValue<int>(out var intNumber))
        {
            builder.Append(intNumber.ToString(CultureInfo.InvariantCulture));
            return;
        }

        if (value.TryGetValue<double>(out var doubleNumber))
        {
            builder.Append(doubleNumber.ToString("R", CultureInfo.InvariantCulture));
            return;
        }

        builder.Append(value.ToJsonString());
    }

    private static string DecimalText(decimal value)
    {
        var text = value.ToString(CultureInfo.InvariantCulture);
        if (text.Contains('.', StringComparison.Ordinal))
        {
            text = text.TrimEnd('0').TrimEnd('.');
        }

        return text == "-0" ? "0" : text;
    }
}
