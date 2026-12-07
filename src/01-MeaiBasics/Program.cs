// ─────────────────────────────────────────────────────────────────────────────
// Module 4 demo — Microsoft.Extensions.AI (MEAI) in 6 steps
// Run:  dotnet run -- 1   (or 2..6, or no arg for a menu)
// ─────────────────────────────────────────────────────────────────────────────
using System.ComponentModel;
using DotNetAI.Shared;
using MeaiBasics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

IChatClient baseClient = AIClient.CreateChatClient();
Console.WriteLine($"Provider: {AIClient.Provider} | Model: {AIClient.Model}\n");

var choice = args.FirstOrDefault() ?? Menu();
switch (choice)
{
    case "1": await HelloAsync(); break;
    case "2": await StreamingAsync(); break;
    case "3": await MultiTurnAsync(); break;
    case "4": await FunctionCallingAsync(); break;
    case "5": await StructuredOutputAsync(); break;
    case "6": await MiddlewarePipelineAsync(); break;
    default: Console.WriteLine("Pick 1-6"); break;
}

static string Menu()
{
    Console.WriteLine("""
        1. Hello IChatClient
        2. Streaming responses
        3. Multi-turn chat (history)
        4. Function calling (tools)
        5. Structured output (GetResponseAsync<T>)
        6. Middleware pipeline (logging + caching + PII redaction)
        """);
    Console.Write("Choose: ");
    return Console.ReadLine() ?? "1";
}

// 1 ── The one interface: IChatClient ─────────────────────────────────────────
async Task HelloAsync()
{
    ChatResponse response = await baseClient.GetResponseAsync(
        "In two sentences, what is Microsoft.Extensions.AI for a .NET developer?");

    Console.WriteLine(response.Text);
    Console.WriteLine($"\nTokens → in: {response.Usage?.InputTokenCount}, out: {response.Usage?.OutputTokenCount}");
}

// 2 ── Streaming: tokens arrive as they are generated ──────────────────────────
async Task StreamingAsync()
{
    await foreach (ChatResponseUpdate update in baseClient.GetStreamingResponseAsync(
        "Write a 6-line poem about ASP.NET Core meeting an LLM."))
    {
        Console.Write(update.Text);
    }
    Console.WriteLine();
}

// 3 ── Multi-turn: YOU own the history. LLMs are stateless. ────────────────────
async Task MultiTurnAsync()
{
    List<ChatMessage> history =
    [
        new(ChatRole.System, "You are a concise .NET mentor. Answer in max 3 sentences.")
    ];

    while (true)
    {
        Console.Write("\nYou (empty to exit): ");
        var input = Console.ReadLine();
        if (string.IsNullOrWhiteSpace(input)) break;

        history.Add(new ChatMessage(ChatRole.User, input));

        List<ChatResponseUpdate> updates = [];
        Console.Write("AI: ");
        await foreach (var update in baseClient.GetStreamingResponseAsync(history))
        {
            Console.Write(update.Text);
            updates.Add(update);
        }
        Console.WriteLine();

        history.AddMessages(updates);          // keep the assistant reply in history
        Console.WriteLine($"  [history now has {history.Count} messages]");
    }
}

// 4 ── Function calling: the model asks, MEAI invokes your C# method ───────────
async Task FunctionCallingAsync()
{
    IChatClient client = baseClient
        .AsBuilder()
        .UseFunctionInvocation()               // the magic: auto-invoke tools in a loop
        .Build();

    var options = new ChatOptions
    {
        Tools =
        [
            AIFunctionFactory.Create(OrderTools.GetOrderStatus),
            AIFunctionFactory.Create(OrderTools.GetDeliveryEstimate)
        ]
    };

    var response = await client.GetResponseAsync(
        "Where is my order ORD-1001 and when will it reach Pune?", options);

    Console.WriteLine(response.Text);

    Console.ForegroundColor = ConsoleColor.DarkGray;
    Console.WriteLine("\n--- what actually happened ---");
    foreach (var msg in response.Messages)
        foreach (var content in msg.Contents)
            Console.WriteLine(content switch
            {
                FunctionCallContent call => $"model → call {call.Name}({string.Join(", ", call.Arguments ?? new Dictionary<string, object?>())})",
                FunctionResultContent result => $"app   → result {result.Result}",
                TextContent text => $"model → text ({text.Text.Length} chars)",
                _ => content.GetType().Name
            });
    Console.ResetColor();
}

// 5 ── Structured output: typed C# objects instead of string parsing ───────────
async Task StructuredOutputAsync()
{
    var email = """
        Hi team, this is Priya Sharma (priya@contoso.in). My order ORD-1003 arrived with a
        cracked screen. I need a replacement before 15th, it's a gift. Very disappointed!
        """;

    ChatResponse<SupportEmail> result = await baseClient.GetResponseAsync<SupportEmail>(
        $"Extract the details from this support email:\n{email}");

    SupportEmail data = result.Result;
    Console.WriteLine($"Customer : {data.CustomerName} <{data.Email}>");
    Console.WriteLine($"Order    : {data.OrderId}");
    Console.WriteLine($"Issue    : {data.Issue}");
    Console.WriteLine($"Wants    : {data.RequestedAction}");
    Console.WriteLine($"Urgency  : {data.Urgency} | Sentiment: {data.Sentiment}");
}

// 6 ── Middleware: same idea as ASP.NET Core pipeline, but for AI calls ────────
async Task MiddlewarePipelineAsync()
{
    using var loggerFactory = LoggerFactory.Create(b => b.AddConsole().SetMinimumLevel(LogLevel.Debug));
    IDistributedCache cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));

    IChatClient client = baseClient
        .AsBuilder()
        .UseDistributedCache(cache)                         // identical prompt → served from cache
        .Use(inner => new PiiRedactingChatClient(inner))     // your own custom middleware
        .UseLogging(loggerFactory)                          // logs what actually goes to the model
        .Build();

    var prompt = "My email is rahul.k@fabrikam.com and phone is +91 98765 43210. Summarise: I want to upgrade my plan.";

    for (int i = 1; i <= 2; i++)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var response = await client.GetResponseAsync(prompt);
        Console.WriteLine($"\nCall {i} ({sw.ElapsedMilliseconds} ms): {response.Text}");
    }
    Console.WriteLine("\nNotice: call 2 is near-instant (cache), and the logs show the PII never reached the model.");
}

// ── Supporting types ─────────────────────────────────────────────────────────
namespace MeaiBasics
{
    public static class OrderTools
    {
        [Description("Gets the current status of a customer order")]
        public static string GetOrderStatus([Description("Order id, e.g. ORD-1001")] string orderId) =>
            orderId.ToUpperInvariant() switch
            {
                "ORD-1001" => "Shipped from Ahmedabad warehouse on 28 Nov via BlueDart, AWB 7788123",
                "ORD-1002" => "Delivered on 25 Nov",
                _ => "Order not found"
            };

        [Description("Estimates delivery days from the Ahmedabad warehouse to a city")]
        public static int GetDeliveryEstimate([Description("Destination city")] string city) =>
            city.ToLowerInvariant() switch
            {
                "ahmedabad" => 1,
                "pune" or "mumbai" => 3,
                "bengaluru" or "chennai" => 4,
                _ => 6
            };
    }

    public sealed record SupportEmail(
        string CustomerName, string Email, string OrderId, string Issue,
        string RequestedAction, string Urgency, string Sentiment);
}
