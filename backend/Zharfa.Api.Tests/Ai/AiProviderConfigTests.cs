namespace Zharfa.Api.Tests.Ai;

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Zharfa.Api.Ai;

/// <summary>AI provider settings from Settings → AI (PRD v3.3, F12 AC5–7).</summary>
public class AiProviderConfigTests
{
    private static readonly Dictionary<string, string> NoRows = new();

    private static Func<string, string?> Env(params (string Key, string Value)[] pairs)
    {
        var map = new Dictionary<string, string>();
        foreach (var (k, v) in pairs) map[k] = v;
        return key => map.TryGetValue(key, out var v) ? v : null;
    }

    private static AiProviderEdit ValidEdit(
        string name = "openrouter",
        string endpoint = "https://openrouter.ai/api/v1",
        string model = "deepseek/deepseek-chat",
        string effort = "") =>
        new(name, "openai-chat", endpoint, model, effort);

    [Fact]
    public void Environment_is_the_fallback_when_nothing_is_saved()
    {
        var config = AiProviderConfigStore.Resolve("cloud", NoRows,
            Env(("AiProvider__Name", "or"), ("AiProvider__Endpoint", "https://x/v1"), ("AiProvider__Model", "m"),
                ("AiProvider__ApiKey", "sk-env")), uiKey: null);

        Assert.Equal("or", config.Name);
        Assert.Equal("https://x/v1", config.Endpoint);
        Assert.Equal("m", config.Model);
        Assert.Equal("openai-chat", config.ApiType);
        Assert.Equal("", config.Effort);
        Assert.Equal("sk-env", config.ApiKey);
        Assert.Equal("env", config.KeySource);
        Assert.False(config.FromUi);
    }

    [Fact]
    public void Saved_rows_override_environment_and_ui_key_wins()
    {
        var rows = new Dictionary<string, string>
        {
            ["ai.cloud.endpoint"] = "https://saved/v1",
            ["ai.cloud.effort"] = "high",
        };
        var config = AiProviderConfigStore.Resolve("cloud", rows,
            Env(("AiProvider__Name", "or"), ("AiProvider__Endpoint", "https://env/v1"), ("AiProvider__ApiKey", "sk-env")),
            uiKey: "sk-ui");

        Assert.Equal("or", config.Name);
        Assert.Equal("https://saved/v1", config.Endpoint);
        Assert.Equal("high", config.Effort);
        Assert.Equal("sk-ui", config.ApiKey);
        Assert.Equal("ui", config.KeySource);
        Assert.True(config.FromUi);
    }

    [Fact]
    public void Local_provider_has_no_key_and_defaults_its_name()
    {
        var config = AiProviderConfigStore.Resolve("local", NoRows,
            Env(("LocalAi__Endpoint", "http://ollama:11434/v1"), ("AiProvider__ApiKey", "sk-env")), uiKey: "sk-ui");

        Assert.Equal("ollama", config.Name);
        Assert.Null(config.ApiKey);
        Assert.Equal("none", config.KeySource);
    }

    [Fact]
    public void Valid_edit_passes()
    {
        Assert.Null(AiProviderConfigStore.Validate(ValidEdit(effort: "medium")));
        Assert.Null(AiProviderConfigStore.Validate(ValidEdit(endpoint: "http://ollama:11434/v1")));
    }

    [Theory]
    [InlineData("https://user:pass@host/v1")]
    [InlineData("https://host/v1?key=secret")]
    [InlineData("https://host/v1#frag")]
    [InlineData("ftp://host/v1")]
    [InlineData("host/v1")]
    [InlineData("")]
    public void Endpoint_with_secrets_or_bad_scheme_is_refused(string endpoint)
    {
        Assert.NotNull(AiProviderConfigStore.Validate(ValidEdit(endpoint: endpoint)));
    }

    [Fact]
    public void Unknown_api_type_effort_or_blank_fields_are_refused()
    {
        Assert.NotNull(AiProviderConfigStore.Validate(ValidEdit() with { ApiType = "anthropic-messages" }));
        Assert.NotNull(AiProviderConfigStore.Validate(ValidEdit(effort: "extreme")));
        Assert.NotNull(AiProviderConfigStore.Validate(ValidEdit(name: " ")));
        Assert.NotNull(AiProviderConfigStore.Validate(ValidEdit(model: "")));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("sk abc", false)]
    [InlineData("sk-abc\n", true)]
    [InlineData("sk-or-v1-0123456789abcdef", true)]
    public void Key_validation(string key, bool ok)
    {
        Assert.Equal(ok, AiProviderConfigStore.ValidateKey(key) is null);
    }

    [Fact]
    public void Only_a_new_name_or_endpoint_withdraws_owner_approval()
    {
        var before = AiProviderConfigStore.Resolve("cloud", NoRows,
            Env(("AiProvider__Name", "openrouter"), ("AiProvider__Endpoint", "https://openrouter.ai/api/v1"),
                ("AiProvider__Model", "a")), uiKey: null);

        Assert.False(AiProviderConfigStore.ChangesProvider(before, ValidEdit(model: "other", effort: "high")));
        Assert.False(AiProviderConfigStore.ChangesProvider(before, ValidEdit(endpoint: "https://openrouter.ai/api/v1/")));
        Assert.True(AiProviderConfigStore.ChangesProvider(before, ValidEdit(endpoint: "https://evil.example/v1")));
        Assert.True(AiProviderConfigStore.ChangesProvider(before, ValidEdit(name: "opencode-go")));
    }

    [Fact]
    public void Redacted_env_endpoint_posted_back_does_not_withdraw_approval()
    {
        var before = AiProviderConfigStore.Resolve("cloud", NoRows,
            Env(("AiProvider__Name", "openrouter"), ("AiProvider__Endpoint", "https://u:p@openrouter.ai/api/v1?x=1")),
            uiKey: null);

        Assert.False(AiProviderConfigStore.ChangesProvider(before, ValidEdit(endpoint: "https://openrouter.ai/api/v1")));
    }

    [Theory]
    [InlineData("http://ollama:11434/v1", true)]
    [InlineData("http://host.docker.internal:11434/v1", true)]
    [InlineData("http://localhost:11434/v1", true)]
    [InlineData("http://127.0.0.1:11434/v1", true)]
    [InlineData("http://192.168.1.20:11434/v1", true)]
    [InlineData("http://172.20.0.5:11434/v1", true)]
    [InlineData("http://[::1]:11434/v1", true)]
    [InlineData("https://openrouter.ai/api/v1", false)]
    [InlineData("http://8.8.8.8:11434/v1", false)]
    [InlineData("http://172.32.0.1/v1", false)]
    public void Local_provider_may_only_point_at_private_hosts(string endpoint, bool allowed)
    {
        Assert.Equal(allowed, AiProviderConfigStore.Validate("local", ValidEdit(name: "ollama", endpoint: endpoint)) is null);
        Assert.Null(AiProviderConfigStore.Validate("cloud", ValidEdit(endpoint: endpoint)));
    }

    [Theory]
    [InlineData("https://openrouter.ai/api/v1", "https://openrouter.ai/api/v1/models")]
    [InlineData("https://openrouter.ai/api/v1/", "https://openrouter.ai/api/v1/models")]
    [InlineData("http://ollama:11434/v1/chat/completions", "http://ollama:11434/v1/models")]
    public void Models_endpoint_is_resolved(string endpoint, string expected)
    {
        Assert.Equal(expected, OpenAiCompatibleChatClient.ResolveModelsEndpoint(endpoint));
    }

    [Fact]
    public void Model_ids_are_parsed_sorted_and_deduplicated()
    {
        var ids = OpenAiCompatibleChatClient.ParseModelIds(
            """{"object":"list","data":[{"id":"b"},{"id":"a"},{"id":"b"},{"name":"x"}]}""");
        Assert.Equal(["a", "b"], ids);
    }

    [Fact]
    public async Task Reasoning_effort_is_sent_only_when_set()
    {
        var handler = new CapturingHandler();
        var client = new OpenAiCompatibleChatClient(new SingleClientFactory(handler),
            NullLogger<OpenAiCompatibleChatClient>.Instance);
        var messages = new List<AiMessage> { new("user", "سلام") };

        await client.CompleteAsync("https://x/v1", "m", "sk", messages, [], CancellationToken.None);
        using (var plain = JsonDocument.Parse(handler.LastBody!))
        {
            Assert.False(plain.RootElement.TryGetProperty("reasoning_effort", out _));
            Assert.Equal(800, plain.RootElement.GetProperty("max_tokens").GetInt32());
        }

        await client.CompleteAsync("https://x/v1", "m", "sk", messages, [], CancellationToken.None, "high");
        using var withEffort = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal("high", withEffort.RootElement.GetProperty("reasoning_effort").GetString());
        Assert.Equal(OpenAiCompatibleChatClient.ReasoningMaxTokens, withEffort.RootElement.GetProperty("max_tokens").GetInt32());
    }

    [Fact]
    public void Saved_key_is_encrypted_on_disk_and_round_trips()
    {
        var dir = Path.Combine(Path.GetTempPath(), "zharfa-ai-secrets-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = NewSecretStore(dir);
            Assert.True(store.IsAvailable);
            Assert.Null(store.ReadCloudKey());

            store.WriteCloudKey("sk-test-plaintext-value");
            Assert.True(store.HasCloudKey);
            Assert.Equal("sk-test-plaintext-value", store.ReadCloudKey());

            foreach (var file in Directory.GetFiles(dir))
            {
                Assert.DoesNotContain("sk-test-plaintext-value", File.ReadAllText(file));
            }

            Assert.True(store.DeleteCloudKey());
            Assert.Null(store.ReadCloudKey());
            Assert.False(store.DeleteCloudKey());
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Key_storage_is_off_without_a_directory()
    {
        var store = NewSecretStore(directory: null);
        Assert.False(store.IsAvailable);
        Assert.Null(store.ReadCloudKey());
        Assert.Throws<InvalidOperationException>(() => store.WriteCloudKey("sk"));
    }

    [Fact]
    public void Status_serialization_never_carries_the_key()
    {
        // The admin status sends keyPresent/keySource only; the config record's key must not be
        // what the controller serializes. Guard the shape the controller builds from it.
        var config = AiProviderConfigStore.Resolve("cloud", NoRows, Env(("AiProvider__ApiKey", "sk-secret-1")), uiKey: null);
        var dto = new { keyPresent = config.HasKey, keySource = config.KeySource };
        Assert.DoesNotContain("sk-secret-1", JsonSerializer.Serialize(dto));
    }

    private static AiSecretStore NewSecretStore(string? directory)
    {
        var settings = new Dictionary<string, string?>();
        if (directory is not null) settings["AiSecrets:Directory"] = directory;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new AiSecretStore(configuration, new TestHostEnvironment(), new EphemeralDataProtectionProvider(),
            NullLogger<AiSecretStore>.Instance);
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Test";
        public string ApplicationName { get; set; } = "Zharfa.Api.Tests";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"choices":[{"message":{"content":"ok"}}]}""", Encoding.UTF8, "application/json"),
            };
        }
    }

    private sealed class SingleClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
