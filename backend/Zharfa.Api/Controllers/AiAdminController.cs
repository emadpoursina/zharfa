namespace Zharfa.Api.Controllers;

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Zharfa.Api.Ai;
using Zharfa.Api.Audit;
using Zharfa.Api.Data;
using Zharfa.Api.Security;

public record AiAdminTestRequest(string? Target);

public record AiAdminCloudRequest(bool Enabled, string? OwnerApprovalNote);

public record AiAdminProviderRequest(string? Name, string? ApiType, string? Endpoint, string? Model, string? Effort);

public record AiAdminKeyRequest(string? ApiKey);

[ApiController]
[Route("api/admin/ai")]
[Authorize(Policy = Permissions.Admin)]
public class AiAdminController(
    OllamaAiProvider localProvider,
    CloudAiProvider cloudProvider,
    AiProviderSettings settings,
    AiProviderConfigStore configStore,
    AiSecretStore secretStore,
    OpenAiCompatibleChatClient chatClient,
    IAuditLogger auditLogger) : ControllerBase
{
    private const string AggregatesOnlyNotice =
        "در صورت فعال بودن ارائه‌دهنده ابری، تنها نتایج تجمیعی برای آن ارسال می‌شود.";

    [HttpGet("")]
    public async Task<IActionResult> GetStatus(CancellationToken ct)
    {
        var snapshot = await settings.GetSnapshotAsync(ct);
        var localStatus = localProvider.GetStatus();
        var cloudStatus = cloudProvider.GetStatus();

        var localConfig = configStore.GetLocal();
        var cloudConfig = configStore.GetCloud();

        var answeringProvider = snapshot.CloudEnabled ? "cloud" : "local";

        // Never the key itself: only whether one is present and where it comes from.
        return Ok(new
        {
            answeringProvider,
            aggregatesOnlyNotice = AggregatesOnlyNotice,
            apiTypes = AiProviderConfigStore.ApiTypes,
            efforts = AiProviderConfigStore.Efforts,
            keyStorageAvailable = secretStore.IsAvailable,
            local = new
            {
                name = localStatus.Name,
                endpoint = localStatus.Endpoint,
                model = localStatus.Model,
                apiType = localConfig.ApiType,
                effort = localConfig.Effort,
                fromUi = localConfig.FromUi,
                configured = localStatus.Configured,
                isDefault = true
            },
            cloud = new
            {
                name = cloudStatus.Name,
                endpoint = cloudStatus.Endpoint,
                model = cloudStatus.Model,
                apiType = cloudConfig.ApiType,
                effort = cloudConfig.Effort,
                fromUi = cloudConfig.FromUi,
                keyPresent = cloudConfig.HasKey,
                keySource = cloudConfig.KeySource,
                configured = cloudStatus.Configured,
                enabled = snapshot.CloudEnabled,
                ownerApprovalRecorded = !string.IsNullOrWhiteSpace(snapshot.ApprovalNote)
            }
        });
    }

    /// <summary>Saves a provider's name, API type, endpoint, model and effort (PRD v3.3, F12 AC6–7).</summary>
    [HttpPut("{target}")]
    public async Task<IActionResult> SaveProvider(
        string target,
        [FromBody] AiAdminProviderRequest? request,
        CancellationToken ct)
    {
        target = (target ?? string.Empty).Trim().ToLowerInvariant();
        if (!AiProviderConfigStore.IsTarget(target) || request is null)
        {
            return BadRequest(new { message = "داده‌های ورودی نامعتبر است." });
        }

        var edit = new AiProviderEdit(request.Name, request.ApiType, request.Endpoint, request.Model, request.Effort);
        var error = AiProviderConfigStore.Validate(target, edit);
        if (error is not null)
        {
            return BadRequest(new { message = error });
        }

        var result = await configStore.SaveAsync(target, edit, ct);

        await auditLogger.RecordAsync(
            new AuditEntry(
                AuditActions.SettingsAiProviderChanged,
                Target: target,
                Detail: AuditDetail.Of(
                    ("op", "save"),
                    ("name", result.Config.Name),
                    ("endpoint", OpenAiCompatibleChatClient.RedactEndpoint(result.Config.Endpoint)),
                    ("model", result.Config.Model),
                    ("effort", result.Config.Effort),
                    ("approvalWithdrawn", result.ApprovalWithdrawn ? "true" : "false"))),
            ct);

        return await StatusWith(result.ApprovalWithdrawn
            ? "ارائه‌دهنده ابری تغییر کرد؛ تأیید مالک لغو و ارائه‌دهنده ابری غیرفعال شد. برای فعال‌سازی دوباره یادداشت تأیید تازه ثبت کنید."
            : "تنظیمات ذخیره شد.", ct);
    }

    /// <summary>Saves or replaces the cloud key in the encrypted key file. The value is never returned.</summary>
    [HttpPut("cloud/key")]
    public async Task<IActionResult> SaveCloudKey(
        [FromBody] AiAdminKeyRequest? request,
        CancellationToken ct)
    {
        if (!secretStore.IsAvailable)
        {
            return Conflict(new { message = "ذخیره کلید از این صفحه روی این نصب فعال نیست (AiSecrets__Directory تنظیم نشده)." });
        }

        var error = AiProviderConfigStore.ValidateKey(request?.ApiKey);
        if (error is not null)
        {
            return BadRequest(new { message = error });
        }

        var replaced = secretStore.HasCloudKey;
        secretStore.WriteCloudKey(request!.ApiKey!.Trim());
        configStore.Invalidate();

        await auditLogger.RecordAsync(
            new AuditEntry(
                AuditActions.SettingsAiProviderChanged,
                Target: "cloud",
                Detail: AuditDetail.Of(("op", replaced ? "key_replace" : "key_save"))),
            ct);

        return await StatusWith(replaced ? "کلید جایگزین شد." : "کلید ذخیره شد.", ct);
    }

    /// <summary>Deletes the saved cloud key; an environment key, if any, becomes the key again.</summary>
    [HttpDelete("cloud/key")]
    public async Task<IActionResult> DeleteCloudKey(CancellationToken ct)
    {
        var deleted = secretStore.DeleteCloudKey();
        configStore.Invalidate();

        await auditLogger.RecordAsync(
            new AuditEntry(
                AuditActions.SettingsAiProviderChanged,
                Target: "cloud",
                Detail: AuditDetail.Of(("op", "key_delete"), ("deleted", deleted ? "true" : "false"))),
            ct);

        var envKeyRemains = configStore.GetCloud().KeySource == "env";
        return await StatusWith(
            !deleted ? "کلیدی در این صفحه ذخیره نشده بود."
            : envKeyRemains ? "کلید حذف شد؛ کلید تنظیم‌شده در محیط سرور (.env) اکنون استفاده می‌شود."
            : "کلید حذف شد.",
            ct);
    }

    /// <summary>Lists the model ids the provider's saved endpoint offers.</summary>
    [HttpGet("{target}/models")]
    public async Task<IActionResult> ListModels(string target, CancellationToken ct)
    {
        target = (target ?? string.Empty).Trim().ToLowerInvariant();
        if (!AiProviderConfigStore.IsTarget(target))
        {
            return BadRequest(new { message = "هدف باید 'local' یا 'cloud' باشد." });
        }

        var config = configStore.Get(target);
        try
        {
            var models = await chatClient.ListModelsAsync(config.Endpoint, config.ApiKey, ct);
            return Ok(new { ok = true, models, message = $"{models.Count} مدل یافت شد." });
        }
        catch (AiException ex)
        {
            return Ok(new { ok = false, models = Array.Empty<string>(), message = RedactionHelper.Scrub(ex.Message) });
        }
    }

    private async Task<IActionResult> StatusWith(string message, CancellationToken ct)
    {
        var status = await GetStatus(ct);
        if (status is OkObjectResult { Value: { } value })
        {
            var json = System.Text.Json.JsonSerializer.SerializeToNode(value, JsonOptions)!.AsObject();
            json["message"] = message;
            return Ok(json);
        }
        return status;
    }

    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions =
        new(System.Text.Json.JsonSerializerDefaults.Web);

    [HttpPost("test")]
    public async Task<IActionResult> Test(
        [FromBody] AiAdminTestRequest? request,
        CancellationToken ct)
    {
        var target = (request?.Target ?? string.Empty).Trim().ToLowerInvariant();
        if (target != "local" && target != "cloud")
        {
            return BadRequest(new { message = "هدف آزمون باید 'local' یا 'cloud' باشد." });
        }

        IAiProvider provider = target == "cloud" ? cloudProvider : localProvider;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(10));

        var pingMessages = new List<AiMessage>
        {
            new("user", "سلام، لطفاً یک کلمه پاسخ دهید.")
        };

        bool ok = false;
        string message;

        try
        {
            if (!provider.IsConfigured)
            {
                ok = false;
                message = "ارائه‌دهنده هوش مصنوعی پیکربندی نشده است.";
            }
            else
            {
                await provider.CompleteAsync(pingMessages, Array.Empty<AiToolSpec>(), cts.Token);
                ok = true;
                message = "اتصال برقرار شد.";
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            ok = false;
            message = "پاسخ سرویس هوش مصنوعی به دلیل اتمام زمان مهلت دریافت نشد (timeout).";
        }
        catch (AiException ex)
        {
            ok = false;
            message = RedactionHelper.Scrub(ex.Message);
        }
        catch (Exception ex)
        {
            ok = false;
            message = RedactionHelper.Scrub(ex.Message);
        }

        await auditLogger.RecordAsync(
            new AuditEntry(
                AuditActions.SettingsAiProviderChanged,
                Target: target,
                Detail: AuditDetail.Of(
                    ("op", "test"),
                    ("target", target),
                    ("ok", ok ? "true" : "false"))),
            ct);

        return Ok(new { ok, message });
    }

    [HttpPost("cloud")]
    public async Task<IActionResult> SetCloud(
        [FromBody] AiAdminCloudRequest? request,
        CancellationToken ct)
    {
        if (request == null)
        {
            return BadRequest(new { message = "داده‌های ورودی نامعتبر است." });
        }

        if (request.Enabled && !AiProviderSettings.IsUsableApprovalNote(request.OwnerApprovalNote))
        {
            return BadRequest(new { message = "یادداشت تأیید مدیرعامل الزامی است." });
        }

        var adminUsername = User.Identity?.Name ?? "admin";
        await settings.SetCloudAsync(request.Enabled, request.OwnerApprovalNote, adminUsername, ct);

        var detailPairs = request.Enabled
            ? [("op", "enable"), ("noteRecorded", "true")]
            : new (string Key, string? Value)[] { ("op", "disable") };

        await auditLogger.RecordAsync(
            new AuditEntry(
                AuditActions.SettingsAiProviderChanged,
                Target: "cloud",
                Detail: AuditDetail.Of(detailPairs)),
            ct);

        return await GetStatus(ct);
    }
}
