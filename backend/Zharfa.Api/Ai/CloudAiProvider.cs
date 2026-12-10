namespace Zharfa.Api.Ai;

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Cloud AI provider implementation using OpenAI-compatible chat completions protocol.
/// Settings come from Settings → AI, falling back to the server environment
/// (<see cref="AiProviderConfigStore"/>). Never exposes secrets or API keys.
/// </summary>
public class CloudAiProvider(
    OpenAiCompatibleChatClient chatClient,
    AiProviderConfigStore configStore) : IAiProvider
{
    private AiProviderConfig Config => configStore.GetCloud();

    public bool IsConfigured
    {
        get
        {
            var c = Config;
            return !string.IsNullOrWhiteSpace(c.Name) &&
                   !string.IsNullOrWhiteSpace(c.Endpoint) &&
                   !string.IsNullOrWhiteSpace(c.Model);
        }
    }

    public ProviderStatus GetStatus()
    {
        var c = Config;
        return new ProviderStatus(c.Name, OpenAiCompatibleChatClient.RedactEndpoint(c.Endpoint), c.Model, IsConfigured);
    }

    public static string ResolveEndpoint(string endpoint) =>
        OpenAiCompatibleChatClient.ResolveEndpoint(endpoint);

    public async Task<AiTurn> CompleteAsync(
        IReadOnlyList<AiMessage> messages,
        IReadOnlyList<AiToolSpec> tools,
        CancellationToken ct)
    {
        if (!IsConfigured)
        {
            throw new AiException("سرویس هوش مصنوعی پیکربندی نشده است.");
        }

        var c = Config;
        return await chatClient.CompleteAsync(c.Endpoint, c.Model, c.ApiKey, messages, tools, ct, c.Effort);
    }

    public async Task ProbeLivenessAsync(CancellationToken ct)
    {
        if (!IsConfigured)
        {
            throw new AiException("سرویس هوش مصنوعی ابری پیکربندی نشده است.");
        }

        var c = Config;
        await chatClient.ProbeLivenessAsync(c.Endpoint, c.Model, c.ApiKey, ct);
    }
}
