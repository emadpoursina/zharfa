namespace Zharfa.Api.Mabna.Sync;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Zharfa.Api.Platform;

/// <summary>
/// Result of the pre-run checks. A refusal carries the reason code of contracts/api.md §4.1
/// (<c>source-not-configured</c>, <c>source-map-invalid</c>, <c>login-not-read-only</c>).
/// </summary>
public sealed record SyncPreflightResult(
    bool Configured,
    bool MapValid,
    IReadOnlyList<string> MapProblems,
    string? RefusalReason,
    string? RefusalMessage,
    SourceMap? Map,
    bool SourceUnreachable = false,
    IReadOnlyList<string>? MapWarnings = null)
{
    public bool Refused => RefusalReason is not null;

    /// <summary>
    /// Non-refusing notes for the Data sync page (Phase 8, spec 010): a Release 2 entity that is
    /// mapped but not verified for production, or verified with an unusable essential item, is never read; one warning names each skipped entity
    /// so the missing table counts are explained. Empty in demo mode.
    /// </summary>
    public IReadOnlyList<string> Warnings => MapWarnings ?? Array.Empty<string>();
}

public interface ISyncPreflight
{
    /// <param name="probeLogin">True before a run: the read-only login is checked. Status reads pass false.</param>
    Task<SyncPreflightResult> CheckAsync(bool probeLogin, CancellationToken cancellationToken);
}

/// <summary>
/// Checks, in order: connector and map configured; the map loads and passes the validator
/// (contracts/source-map.md rules 1–6); the required items are usable in this data mode; the
/// read-only login is confirmed (the probe runs only before a run). Messages are bilingual and
/// name no connection string, host, login or real object.
/// </summary>
public sealed class SyncPreflight(
    IOptions<MabnaSourceOptions> sourceOptions,
    IOptions<MabnaSyncOptions> syncOptions,
    MabnaObjectPolicy policy,
    MabnaReadOnlyGate gate,
    DataModeOptions dataMode) : ISyncPreflight
{
    public async Task<SyncPreflightResult> CheckAsync(bool probeLogin, CancellationToken cancellationToken)
    {
        if (!sourceOptions.Value.IsEnabled || !syncOptions.Value.IsConfigured)
        {
            return Refuse(false, [], "source-not-configured",
                "همگام‌سازی پیکربندی نشده است (ConnectionStrings__Mabna و MabnaSync__SourceMapFile). " +
                "Sync is not configured (ConnectionStrings__Mabna and MabnaSync__SourceMapFile).");
        }

        var load = SourceMap.LoadFromFile(syncOptions.Value.SourceMapFile);
        var problems = load.Problems.Select(p => p.Message).ToList();
        if (load.Map is null)
        {
            return Refuse(true, problems, "source-map-invalid",
                "نقشه منبع معتبر نیست؛ همگام‌سازی آغاز نشد. Source map is invalid; sync not started.");
        }

        problems.AddRange(SourceMapValidator.Validate(load.Map, policy).Select(p => p.Message));
        problems.AddRange(SourceMapRequirements.Problems(load.Map, dataMode.IsProduction));

        // Phase 8 (spec 010, FR-014): a production configuration pointing at the committed made-up
        // Sim* example objects is refused like any other invalid map. Demo/simulator keeps them.
        if (dataMode.IsProduction)
        {
            problems.AddRange(SourceMapProductionGate.Problems(load.Map).Select(p => p.Message));
        }
        if (problems.Count > 0)
        {
            return Refuse(true, problems, "source-map-invalid",
                "نقشه منبع معتبر نیست؛ همگام‌سازی آغاز نشد. Source map is invalid; sync not started.");
        }

        // Release 2 entities that are unverified, or miss a usable essential item, are skipped (never read), not refused: one
        // warning per entity surfaces on the Data sync page.
        var warnings = SourceMapProductionGate.Warnings(load.Map, dataMode.IsProduction);

        if (probeLogin)
        {
            try
            {
                await gate.EnsureReadAllowedAsync(cancellationToken);
                await ProbeReachableAsync(cancellationToken);
            }
            catch (MabnaSourceUnavailableException) when (gate.State == MabnaGateState.WritableBlocked)
            {
                return Refuse(true, problems, "login-not-read-only",
                    "حساب خواندنی Mabna دسترسی نوشتن دارد؛ همگام‌سازی متوقف شد. " +
                    "The Mabna login can write; sync refused.");
            }
            catch (MabnaSourceUnreachableException)
            {
                // Off the company network: the run starts and records its failure with the "company
                // network not reachable" text at once (no backup, no read); the synced copy is kept.
                return new SyncPreflightResult(true, true, problems, null, null, load.Map, SourceUnreachable: true, MapWarnings: warnings);
            }
            catch (MabnaSourceUnavailableException)
            {
                // Other source failure: the run starts and records its own failure.
            }
        }

        return new SyncPreflightResult(true, true, problems, null, null, load.Map, MapWarnings: warnings);
    }

    private static SyncPreflightResult Refuse(bool configured, IReadOnlyList<string> problems, string reason, string message) =>
        new(configured, false, problems, reason, message, null);

    /// <summary>Connect-only check before a run; only "unreachable" is reported, anything else the run records itself.</summary>
    private async Task ProbeReachableAsync(CancellationToken cancellationToken)
    {
        try
        {
            await gate.EnsureReachableAsync(ReachTimeout, cancellationToken);
        }
        catch (MabnaSourceUnreachableException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Login error or another failure: the server answered (or the cause is not the network);
            // the run starts and records its own failure.
        }
    }

    private static readonly TimeSpan ReachTimeout = TimeSpan.FromSeconds(20);
}
