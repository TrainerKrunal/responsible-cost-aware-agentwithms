using System.Collections.Concurrent;
using Microsoft.Extensions.AI;

namespace TokenLab;

public sealed class TokenBudgetExceededException(string message) : Exception(message);

/// <summary>Collects token usage per user, feature and prompt version, and enforces a daily budget per user.</summary>
public sealed class TokenMeter(long dailyBudgetPerUser)
{
    private readonly ConcurrentDictionary<string, long> _perUser = new();
    private readonly ConcurrentBag<(string User, string Feature, string PromptVersion, long In, long Out, decimal Cost)> _calls = [];

    public void EnsureWithinBudget(string user)
    {
        var used = _perUser.GetValueOrDefault(user);
        if (used >= dailyBudgetPerUser)
            throw new TokenBudgetExceededException($"{user} used {used:N0} of {dailyBudgetPerUser:N0} tokens today");
    }

    public void Record(string user, string feature, string promptVersion, UsageDetails? usage)
    {
        long input = usage?.InputTokenCount ?? 0, output = usage?.OutputTokenCount ?? 0;
        _perUser.AddOrUpdate(user, input + output, (_, v) => v + input + output);
        _calls.Add((user, feature, promptVersion, input, output, Lab.Cost(usage)));
    }

    public void PrintReport()
    {
        Console.WriteLine("\nTOKEN REPORT — by prompt version");
        Console.WriteLine($"{"Prompt version",-16}{"Calls",7}{"Avg in",9}{"Avg out",9}{"Est. USD",12}");
        foreach (var g in _calls.GroupBy(c => c.PromptVersion).OrderBy(g => g.Key))
            Console.WriteLine($"{g.Key,-16}{g.Count(),7}{g.Average(c => c.In),9:F0}{g.Average(c => c.Out),9:F0}{g.Sum(c => c.Cost),12:0.000000}");

        Console.WriteLine("\nTOKEN REPORT — by user (daily budget enforced)");
        foreach (var (user, total) in _perUser.OrderBy(kv => kv.Key))
            Console.WriteLine($"  {user,-8} {total,7:N0} tokens");
    }
}

/// <summary>
/// MEAI middleware: reads userId / feature / promptVersion from ChatOptions.AdditionalProperties,
/// blocks over-budget users BEFORE calling the model, and records usage AFTER.
/// The tags are removed before the request goes to the provider.
/// </summary>
public sealed class TokenMeterChatClient(IChatClient inner, TokenMeter meter) : DelegatingChatClient(inner)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        string Tag(string key) => options?.AdditionalProperties?.TryGetValue(key, out var v) == true ? v?.ToString() ?? "unknown" : "unknown";
        var user = Tag("userId");
        var feature = Tag("feature");
        var version = Tag("promptVersion");

        meter.EnsureWithinBudget(user);

        var clean = options?.Clone();
        if (clean?.AdditionalProperties is { } props)
        {
            props.Remove("userId"); props.Remove("feature"); props.Remove("promptVersion");
        }

        var response = await base.GetResponseAsync(messages, clean, cancellationToken);
        meter.Record(user, feature, version, response.Usage);
        return response;
    }
}
