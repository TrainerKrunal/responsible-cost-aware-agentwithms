using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace MeaiBasics;

/// <summary>
/// Custom MEAI middleware. A DelegatingChatClient wraps the next client in the pipeline —
/// exactly like ASP.NET Core middleware wraps the next RequestDelegate.
/// Here we mask emails and phone numbers before anything leaves the building.
/// </summary>
public sealed partial class PiiRedactingChatClient(IChatClient inner) : DelegatingChatClient(inner)
{
    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        => base.GetResponseAsync(Redact(messages), options, cancellationToken);

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var update in base.GetStreamingResponseAsync(Redact(messages), options, cancellationToken))
            yield return update;
    }

    private static IEnumerable<ChatMessage> Redact(IEnumerable<ChatMessage> messages) =>
        messages.Select(m => m.Role == ChatRole.User
            ? new ChatMessage(m.Role, Phone().Replace(Email().Replace(m.Text, "[EMAIL]"), "[PHONE]"))
            : m);

    [GeneratedRegex(@"[\w.+-]+@[\w-]+\.[\w.]+")]
    private static partial Regex Email();

    [GeneratedRegex(@"\+?\d[\d\s-]{8,}\d")]
    private static partial Regex Phone();
}
