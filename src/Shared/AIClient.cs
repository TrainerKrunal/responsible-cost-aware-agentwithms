using System.ClientModel;
using Azure.AI.OpenAI;
using Azure.Identity;
using Microsoft.Extensions.AI;
using OpenAI;

namespace DotNetAI.Shared;

/// <summary>
/// One place to create an <see cref="IChatClient"/> for every demo.
/// Swap providers with an environment variable — the rest of the code never changes.
/// That is the whole point of Microsoft.Extensions.AI.
///
///   AI_PROVIDER = github | azure | openai | ollama   (default: github)
///   AI_MODEL    = model / deployment name            (default depends on provider)
///
///   github : GITHUB_TOKEN                       (free tier, great for training rooms)
///   azure  : AZURE_OPENAI_ENDPOINT [+ AZURE_OPENAI_API_KEY, else Entra ID / az login]
///   openai : OPENAI_API_KEY
///   ollama : OLLAMA_ENDPOINT (default http://localhost:11434/v1)
/// </summary>
public static class AIClient
{
    public static string Provider => Env("AI_PROVIDER", "github").ToLowerInvariant();

    public static string Model => Env("AI_MODEL", Provider switch
    {
        "github" => "openai/gpt-4.1-mini",
        "ollama" => "llama3.2",
        _ => "gpt-4.1-mini"
    });

    public static IChatClient CreateChatClient() => Provider switch
    {
        "azure" => CreateAzureOpenAI(),

        "openai" => new OpenAIClient(Required("OPENAI_API_KEY"))
            .GetChatClient(Model)
            .AsIChatClient(),

        "github" => new OpenAIClient(
                new ApiKeyCredential(Required("GITHUB_TOKEN")),
                new OpenAIClientOptions { Endpoint = new Uri("https://models.github.ai/inference") })
            .GetChatClient(Model)
            .AsIChatClient(),

        "ollama" => new OpenAIClient(
                new ApiKeyCredential("ollama"),
                new OpenAIClientOptions { Endpoint = new Uri(Env("OLLAMA_ENDPOINT", "http://localhost:11434/v1")) })
            .GetChatClient(Model)
            .AsIChatClient(),

        _ => throw new InvalidOperationException($"Unknown AI_PROVIDER '{Provider}'. Use github | azure | openai | ollama.")
    };

    private static IChatClient CreateAzureOpenAI()
    {
        var endpoint = new Uri(Required("AZURE_OPENAI_ENDPOINT"));
        var key = Environment.GetEnvironmentVariable("AZURE_OPENAI_API_KEY");

        AzureOpenAIClient client = string.IsNullOrWhiteSpace(key)
            ? new AzureOpenAIClient(endpoint, new DefaultAzureCredential())   // keyless: az login / managed identity
            : new AzureOpenAIClient(endpoint, new ApiKeyCredential(key));

        return client.GetChatClient(Model).AsIChatClient();
    }

    private static string Env(string name, string fallback) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;

    private static string Required(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } v
            ? v
            : throw new InvalidOperationException($"Environment variable '{name}' is not set (AI_PROVIDER={Provider}).");
}
