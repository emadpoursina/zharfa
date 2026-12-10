namespace Zharfa.Api.Ai;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Zharfa.Api.Platform;

/// <summary>
/// Effective settings of one AI provider. <see cref="ApiKey"/> is server-only: it is never
/// serialized to a client, logged or audited.
/// </summary>
public record AiProviderConfig(
    string Target,
    string Name,
    string ApiType,
    string Endpoint,
    string Model,
    string Effort,
    string? ApiKey,
    string KeySource,
    bool FromUi)
{
    public bool HasKey => !string.IsNullOrWhiteSpace(ApiKey);
}

/// <summary>The fields an Admin edits for one provider in Settings → AI (never the key).</summary>
public record AiProviderEdit(string? Name, string? ApiType, string? Endpoint, string? Model, string? Effort);

public record AiProviderSaveResult(AiProviderConfig Config, bool ApprovalWithdrawn);

/// <summary>
/// Reads and writes the AI provider settings an Admin saves in Settings → AI (PRD v3.3, F12 AC6).
/// Non-secret fields live in <c>install_setting</c> as <c>ai.{target}.{field}</c>; a saved row
/// overrides the install's environment (<c>AiProvider__*</c> / <c>LocalAi__*</c>), which stays the
/// fallback. The cloud key comes from <see cref="AiSecretStore"/>, else <c>AiProvider__ApiKey</c>.
/// Scoped: the database rows are read once per request, on first use.
/// </summary>
public class AiProviderConfigStore(
    NpgsqlDataSource dataSource,
    IConfiguration configuration,
    AiSecretStore secrets)
{
    public const string Cloud = "cloud";
    public const string Local = "local";

    /// <summary>Wire formats the providers speak. Release 1: OpenAI-compatible chat completions only.</summary>
    public const string ApiTypeOpenAiChat = "openai-chat";
    public static readonly IReadOnlyList<string> ApiTypes = [ApiTypeOpenAiChat];

    /// <summary>Reasoning effort values sent as <c>reasoning_effort</c>; empty = not sent.</summary>
    public static readonly IReadOnlyList<string> Efforts = ["", "none", "minimal", "low", "medium", "high"];

    private static readonly string[] Fields = ["name", "api_type", "endpoint", "model", "effort"];

    private Dictionary<string, string>? _rows;
    private readonly Dictionary<string, AiProviderConfig> _resolved = new(StringComparer.Ordinal);

    public static bool IsTarget(string? target) => target is Cloud or Local;

    public static string SettingKey(string target, string field) => $"ai.{target}.{field}";

    public AiProviderConfig GetCloud() => Get(Cloud);

    public AiProviderConfig GetLocal() => Get(Local);

    public AiProviderConfig Get(string target)
    {
        if (_resolved.TryGetValue(target, out var cached))
        {
            return cached;
        }

        _rows ??= LoadRows();
        var uiKey = target == Cloud ? secrets.ReadCloudKey() : null;
        var config = Resolve(target, _rows, key => ConfigurationKeys.Get(configuration, key), uiKey);
        _resolved[target] = config;
        return config;
    }

    /// <summary>Forgets what this request has read, after a save or a key change.</summary>
    public void Invalidate()
    {
        _rows = null;
        _resolved.Clear();
    }

    /// <summary>
    /// Pure resolution: saved rows win per field, the environment fills the rest. The key comes
    /// from the UI key file first, then the environment (cloud only; the local provider has no key).
    /// </summary>
    public static AiProviderConfig Resolve(
        string target,
        IReadOnlyDictionary<string, string> rows,
        Func<string, string?> environment,
        string? uiKey)
    {
        var envPrefix = target == Cloud ? "AiProvider__" : "LocalAi__";
        var fromUi = Fields.Any(f => rows.ContainsKey(SettingKey(target, f)));

        string Field(string field, string envName)
        {
            if (rows.TryGetValue(SettingKey(target, field), out var saved))
            {
                return saved.Trim();
            }
            return envName.Length == 0 ? string.Empty : (environment(envPrefix + envName) ?? string.Empty).Trim();
        }

        var name = Field("name", "Name");
        if (target == Local && name.Length == 0)
        {
            name = "ollama";
        }

        var apiType = Field("api_type", string.Empty);
        if (apiType.Length == 0)
        {
            apiType = ApiTypeOpenAiChat;
        }

        string? apiKey = null;
        var keySource = "none";
        if (target == Cloud)
        {
            if (!string.IsNullOrWhiteSpace(uiKey))
            {
                apiKey = uiKey.Trim();
                keySource = "ui";
            }
            else if (environment(envPrefix + "ApiKey") is { } envKey && !string.IsNullOrWhiteSpace(envKey))
            {
                apiKey = envKey.Trim();
                keySource = "env";
            }
        }

        return new AiProviderConfig(
            target,
            name,
            apiType,
            Field("endpoint", "Endpoint"),
            Field("model", "Model"),
            Field("effort", "Effort"),
            apiKey,
            keySource,
            fromUi);
    }

    /// <summary>
    /// Validates an edit; returns a Persian error, or null when it can be saved.
    /// The endpoint must be an absolute http(s) URL with no user info, query or fragment,
    /// so no secret can ride in it.
    /// </summary>
    public static string? Validate(string target, AiProviderEdit edit)
    {
        var error = Validate(edit);
        if (error is null && target == Local &&
            Uri.TryCreate(edit.Endpoint?.Trim(), UriKind.Absolute, out var uri) && !IsPrivateHost(uri.Host))
        {
            return "ارائه‌دهنده محلی فقط می‌تواند به این رایانه یا شبکه داخلی اشاره کند؛ برای سرویس اینترنتی از ارائه‌دهنده ابری با تأیید مالک استفاده کنید.";
        }
        return error;
    }

    public static string? Validate(AiProviderEdit edit)
    {
        var name = edit.Name?.Trim() ?? string.Empty;
        if (name.Length == 0 || name.Length > 64 || name.Any(char.IsControl))
        {
            return "نام ارائه‌دهنده الزامی است (حداکثر ۶۴ نویسه).";
        }

        if (!ApiTypes.Contains(edit.ApiType?.Trim() ?? string.Empty))
        {
            return "نوع API پشتیبانی نمی‌شود. در این نسخه فقط OpenAI-compatible (chat/completions) پشتیبانی می‌شود.";
        }

        var endpoint = edit.Endpoint?.Trim() ?? string.Empty;
        if (endpoint.Length == 0 || endpoint.Length > 500 ||
            !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return "آدرس پایانه باید یک نشانی کامل http یا https باشد.";
        }
        if (uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0 || endpoint.Contains('@'))
        {
            return "آدرس پایانه نباید نام کاربری، رمز یا پارامتر داشته باشد؛ کلید را در بخش کلید ذخیره کنید.";
        }

        var model = edit.Model?.Trim() ?? string.Empty;
        if (model.Length == 0 || model.Length > 200 || model.Any(char.IsControl))
        {
            return "نام مدل الزامی است (حداکثر ۲۰۰ نویسه).";
        }

        if (!Efforts.Contains(edit.Effort?.Trim() ?? string.Empty))
        {
            return "سطح استدلال (effort) نامعتبر است.";
        }

        return null;
    }

    /// <summary>Validates a key before it is saved; returns a Persian error, or null.</summary>
    public static string? ValidateKey(string? apiKey)
    {
        var key = apiKey?.Trim() ?? string.Empty;
        if (key.Length == 0)
        {
            return "کلید API خالی است.";
        }
        if (key.Length > 4096 || key.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            return "کلید API نامعتبر است (فاصله یا نویسه کنترلی دارد).";
        }
        return null;
    }

    /// <summary>
    /// True when the change moves the cloud provider to another service, which withdraws the
    /// owner approval (PRD v3.3, F12 AC7). Model, effort and key changes do not.
    /// </summary>
    public static bool ChangesProvider(AiProviderConfig before, AiProviderEdit edit) =>
        !string.Equals(before.Name.Trim(), edit.Name?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase) ||
        !string.Equals(
            ComparableEndpoint(before.Endpoint),
            ComparableEndpoint(edit.Endpoint),
            StringComparison.OrdinalIgnoreCase);

    // The page shows (and posts back) the redacted endpoint, so compare redacted forms: an .env
    // endpoint with user info or a query is the same service once those are stripped.
    private static string ComparableEndpoint(string? endpoint) =>
        OpenAiCompatibleChatClient.RedactEndpoint(endpoint ?? string.Empty).Trim().TrimEnd('/');

    /// <summary>
    /// True when a host is on this machine or a private network: loopback or private IP, a
    /// single-label name (a Docker service such as <c>ollama</c>), or a <c>.local</c>,
    /// <c>.internal</c>, <c>.lan</c> or <c>.localhost</c> name. The local provider may only point
    /// there, so a public service cannot be reached without the cloud owner approval (F12 AC3).
    /// </summary>
    public static bool IsPrivateHost(string host)
    {
        host = host.Trim().TrimEnd('.').ToLowerInvariant();
        if (host.Length == 0)
        {
            return false;
        }

        if (System.Net.IPAddress.TryParse(host.Trim('[', ']'), out var ip))
        {
            if (System.Net.IPAddress.IsLoopback(ip))
            {
                return true;
            }
            if (ip.IsIPv4MappedToIPv6)
            {
                ip = ip.MapToIPv4();
            }
            if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            {
                var b = ip.GetAddressBytes();
                return b[0] == 10 ||
                       (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                       (b[0] == 192 && b[1] == 168) ||
                       (b[0] == 169 && b[1] == 254);
            }
            return ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal;
        }

        return !host.Contains('.') ||
               host.EndsWith(".local", StringComparison.Ordinal) ||
               host.EndsWith(".internal", StringComparison.Ordinal) ||
               host.EndsWith(".lan", StringComparison.Ordinal) ||
               host.EndsWith(".localhost", StringComparison.Ordinal);
    }

    /// <summary>
    /// Saves a validated edit. For the cloud provider, a new name or endpoint turns the cloud
    /// provider off and clears the recorded approval in the same transaction.
    /// </summary>
    public async Task<AiProviderSaveResult> SaveAsync(string target, AiProviderEdit edit, CancellationToken ct)
    {
        if (!IsTarget(target))
        {
            throw new ArgumentException("Unknown AI provider target.", nameof(target));
        }
        var error = Validate(target, edit);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        var before = Get(target);
        var withdraw = target == Cloud && ChangesProvider(before, edit);

        var values = new Dictionary<string, string>
        {
            ["name"] = edit.Name!.Trim(),
            ["api_type"] = edit.ApiType!.Trim(),
            ["endpoint"] = edit.Endpoint!.Trim(),
            ["model"] = edit.Model!.Trim(),
            ["effort"] = edit.Effort?.Trim() ?? string.Empty,
        };

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        const string upsertSql =
            "INSERT INTO install_setting (key, value, set_at) VALUES (@key, @value, now()) " +
            "ON CONFLICT (key) DO UPDATE SET value = EXCLUDED.value, set_at = EXCLUDED.set_at;";

        foreach (var (field, value) in values)
        {
            await using var cmd = new NpgsqlCommand(upsertSql, conn, tx);
            cmd.Parameters.AddWithValue("key", SettingKey(target, field));
            cmd.Parameters.AddWithValue("value", value);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        var approvalWithdrawn = false;
        if (withdraw)
        {
            await using (var cmd = new NpgsqlCommand(
                "SELECT value FROM install_setting WHERE key = @key;", conn, tx))
            {
                cmd.Parameters.AddWithValue("key", AiProviderSettings.KeyCloudEnabled);
                approvalWithdrawn = AiProviderSettings.ParseEnabled(await cmd.ExecuteScalarAsync(ct) as string);
            }

            await using (var cmd = new NpgsqlCommand(upsertSql, conn, tx))
            {
                cmd.Parameters.AddWithValue("key", AiProviderSettings.KeyCloudEnabled);
                cmd.Parameters.AddWithValue("value", "false");
                await cmd.ExecuteNonQueryAsync(ct);
            }

            await using (var cmd = new NpgsqlCommand(
                "DELETE FROM install_setting WHERE key = ANY(@keys);", conn, tx))
            {
                cmd.Parameters.AddWithValue("keys", new[]
                {
                    AiProviderSettings.KeyApprovalNote,
                    AiProviderSettings.KeyApprovedBy,
                    AiProviderSettings.KeyApprovedAt,
                });
                await cmd.ExecuteNonQueryAsync(ct);
            }
        }

        await tx.CommitAsync(ct);
        Invalidate();

        return new AiProviderSaveResult(Get(target), approvalWithdrawn);
    }

    private Dictionary<string, string> LoadRows()
    {
        var keys = new[] { Cloud, Local }.SelectMany(t => Fields.Select(f => SettingKey(t, f))).ToArray();
        using var cmd = dataSource.CreateCommand("SELECT key, value FROM install_setting WHERE key = ANY(@keys);");
        cmd.Parameters.AddWithValue("keys", keys);

        var rows = new Dictionary<string, string>(StringComparer.Ordinal);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            rows[reader.GetString(0)] = reader.GetString(1);
        }
        return rows;
    }
}
