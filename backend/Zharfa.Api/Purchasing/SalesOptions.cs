namespace Zharfa.Api.Purchasing;

using System;

/// <summary>
/// Configuration for sales figures (<c>Sales__*</c>, Phase 8 spec 010). Optional: an empty or
/// unset value defaults to the source map's sales-specific <c>salesDiscountBasis.value</c>,
/// never to the purchasing <c>Purchasing__DiscountBasis</c>.
/// </summary>
public sealed class SalesOptions
{
    public const string SectionName = "Sales";
    public const string ConfigurationKey = "Sales__DiscountBasis";

    /// <summary>Null when unset (follow the map's <c>salesDiscountBasis.value</c>).</summary>
    public string? DiscountBasis { get; set; }
}

/// <summary>
/// Sales discount basis rules (FR-015, data-model.md §3–§4). Pure: no I/O. Independent of the
/// purchasing basis: the sales basis comes from the sales-specific map item
/// <c>salesDiscountBasis</c> (value + its own status).
/// </summary>
public static class SalesDiscountBasis
{
    public const string Line = "line";
    public const string LineAndDocument = "lineAndDocument";

    public static bool IsKnown(string? value) => Canonical(value) is not null;

    /// <summary>Canonical form of a known basis (whitespace-tolerant), or null when unknown.</summary>
    public static string? Canonical(string? value)
    {
        var trimmed = value?.Trim();
        return string.Equals(trimmed, Line, StringComparison.OrdinalIgnoreCase) ? Line
            : string.Equals(trimmed, LineAndDocument, StringComparison.OrdinalIgnoreCase) ? LineAndDocument
            : null;
    }

    /// <summary>
    /// True when the map's <c>salesDiscountBasis</c> is usable for figures in this data mode:
    /// a value plus a status that <see cref="Mabna.Sync.SourceMap.IsStatusUsable"/> accepts.
    /// A missing item, an <c>unknown</c>/<c>candidate</c> status (production) or a missing value
    /// leaves the dependent line-amount figures unavailable; it is never a load error.
    /// </summary>
    public static bool IsMapBasisUsable(string? mapValue, string? mapStatus, bool isProduction) =>
        !string.IsNullOrWhiteSpace(mapValue) &&
        IsKnown(mapValue) &&
        Mabna.Sync.SourceMap.IsStatusUsable(mapStatus, isProduction);

    /// <summary>
    /// The effective basis: the configured <c>salesDiscountBasis</c> when set, otherwise the
    /// map's sales-specific value. Null when neither is usable (figures unavailable).
    /// </summary>
    public static string? Effective(string? configured, string? mapValue) =>
        Canonical(configured) ?? Canonical(mapValue);

    /// <summary>
    /// Startup decision (mirrors <see cref="PurchasingDiscountBasis.Validate"/>, but for the
    /// sales basis). Returns null when the configuration may start; otherwise a Persian +
    /// English reason. Rules:
    ///  - a configured <c>salesDiscountBasis</c> must be <c>line</c> or <c>lineAndDocument</c> in every mode;
    ///  - in production, when the map declares a usable <c>salesDiscountBasis</c> (value + status),
    ///    a configured value must equal it (hard refusal, never a silent mismatch);
    ///  - a missing or unusable map <c>salesDiscountBasis</c> never refuses startup: the dependent
    ///    sales line-amount figures are unavailable instead (data-model.md §4).
    /// </summary>
    public static string? Validate(string? configured, bool isProduction, string? mapValue, string? mapStatus)
    {
        if (!string.IsNullOrWhiteSpace(configured) && !IsKnown(configured))
        {
            return $"مقدار {SalesOptions.ConfigurationKey} نامعتبر است؛ فقط \"line\" یا \"lineAndDocument\" مجاز است. " +
                   $"{SalesOptions.ConfigurationKey} must be \"line\" or \"lineAndDocument\".";
        }

        if (!isProduction || string.IsNullOrWhiteSpace(configured))
        {
            return null;
        }

        // Nothing to compare against an unusable map item: figures stay unavailable, not refused.
        if (!IsMapBasisUsable(mapValue, mapStatus, isProduction))
        {
            return null;
        }

        var configuredBasis = Canonical(configured)!;
        var mapBasis = Canonical(mapValue);
        if (mapBasis is null)
        {
            return "پایه تخفیف فروش در نقشه منبع نامعتبر است. The source map salesDiscountBasis.value must be \"line\" or \"lineAndDocument\".";
        }

        if (!string.Equals(configuredBasis, mapBasis, StringComparison.Ordinal))
        {
            return $"{SalesOptions.ConfigurationKey} ({configuredBasis}) با پایه تخفیف فروش تأییدشده در نقشه منبع ({mapBasis}) یکسان نیست؛ " +
                   "در حالت production راه‌اندازی متوقف می‌شود. " +
                   $"{SalesOptions.ConfigurationKey} ({configuredBasis}) differs from the verified source-map sales basis ({mapBasis}); production startup refused.";
        }

        return null;
    }
}
