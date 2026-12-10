namespace Zharfa.Api.Ai;

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Local AI provider implementation using OpenAI-compatible protocol (e.g. Ollama /v1).
/// Settings come from Settings → AI, falling back to LocalAi__* environment settings
/// (<see cref="AiProviderConfigStore"/>). No local API key.
/// </summary>
public class OllamaAiProvider(
    OpenAiCompatibleChatClient chatClient,
    AiProviderConfigStore configStore) : IAiProvider
{
    private AiProviderConfig Config => configStore.GetLocal();

    public bool IsConfigured
    {
        get
        {
            var c = Config;
            return !string.IsNullOrWhiteSpace(c.Endpoint) && !string.IsNullOrWhiteSpace(c.Model);
        }
    }

    public ProviderStatus GetStatus()
    {
        var c = Config;
        return new ProviderStatus(c.Name, OpenAiCompatibleChatClient.RedactEndpoint(c.Endpoint), c.Model, IsConfigured);
    }

    public async Task<AiTurn> CompleteAsync(
        IReadOnlyList<AiMessage> messages,
        IReadOnlyList<AiToolSpec> tools,
        CancellationToken ct)
    {
        if (!IsConfigured)
        {
            throw new AiException("سرویس هوش مصنوعی محلی پیکربندی نشده است.");
        }

        var c = Config;
        return await chatClient.CompleteAsync(c.Endpoint, c.Model, apiKey: null, messages, tools, ct, c.Effort);
    }

    public async Task ProbeLivenessAsync(CancellationToken ct)
    {
        if (!IsConfigured)
        {
            throw new AiException("سرویس هوش مصنوعی محلی پیکربندی نشده است.");
        }

        var c = Config;
        await chatClient.ProbeLivenessAsync(c.Endpoint, c.Model, apiKey: null, ct);
    }
}
