// ─────────────────────────────────────────────────────────────────────────────
// Module 3 demo — Token Lab: where tokens go, how to cut them, how to track them
// Run:  dotnet run -- 1   (or 2..4)
//   1. Token anatomy      — bloated vs lean request, same question
//   2. Prompt caching     — stable prefix = cache hits; a timestamp at the top = cache miss
//   3. Output control     — free text vs MaxOutputTokens vs structured output
//   4. Meter + budget     — middleware that tags every call (feature, prompt version, user)
//                           and blocks a user who exceeds a daily token budget
//
// Prices are EXAMPLE rates for the demo. Set your real ones from the Azure OpenAI pricing page:
//   PRICE_IN_PER_1M, PRICE_OUT_PER_1M, PRICE_CACHED_PER_1M   (USD per 1M tokens)
// ─────────────────────────────────────────────────────────────────────────────
using System.ComponentModel;
using System.Text;
using DotNetAI.Shared;
using Microsoft.Extensions.AI;
using TokenLab;

IChatClient baseClient = AIClient.CreateChatClient();
Console.WriteLine($"Provider: {AIClient.Provider} | Model: {AIClient.Model}\n");

var choice = args.FirstOrDefault() ?? Menu();
switch (choice)
{
    case "1": await AnatomyAsync(); break;
    case "2": await CachingAsync(); break;
    case "3": await OutputControlAsync(); break;
    case "4": await MeterAndBudgetAsync(); break;
    default: Console.WriteLine("Pick 1-4"); break;
}

static string Menu()
{
    Console.WriteLine("""
        1. Token anatomy (bloated vs lean)
        2. Prompt caching (hit vs miss)
        3. Output control (free text vs limits vs structured)
        4. Token meter + per-user budget (middleware)
        """);
    Console.Write("Choose: ");
    return Console.ReadLine() ?? "1";
}

// 1 ── Where do input tokens come from? ───────────────────────────────────────
async Task AnatomyAsync()
{
    const string question = "Where is my order ORD-1001?";

    // BLOATED: long chatty prompt + 20 old turns + 12 tool definitions (most irrelevant)
    var bloatedMessages = new List<ChatMessage>
    {
        new(ChatRole.System, Lab.VerbosePrompt),
    };
    for (int i = 1; i <= 10; i++)
    {
        bloatedMessages.Add(new(ChatRole.User, $"Earlier question {i}: can you tell me about your store opening hours and holiday schedule in detail?"));
        bloatedMessages.Add(new(ChatRole.Assistant, $"Earlier answer {i}: our stores are open 10am to 9pm Monday to Saturday, 11am to 7pm on Sunday, and closed on national holidays."));
    }
    bloatedMessages.Add(new(ChatRole.User, question));
    var bloatedOptions = new ChatOptions { Tools = Lab.ManyTools(), ToolMode = ChatToolMode.None };

    // LEAN: short precise prompt + no stale history + only the tool this task needs
    var leanMessages = new List<ChatMessage>
    {
        new(ChatRole.System, "You are SpanKart support. Answer in 2 short sentences. Use tools for order facts."),
        new(ChatRole.User, question),
    };
    var leanOptions = new ChatOptions { Tools = [AIFunctionFactory.Create(Lab.GetOrderStatus)], ToolMode = ChatToolMode.None };

    var bloated = await baseClient.GetResponseAsync(bloatedMessages, bloatedOptions);
    var lean = await baseClient.GetResponseAsync(leanMessages, leanOptions);

    Lab.PrintHeader();
    Lab.PrintRow("Bloated request", bloated.Usage);
    Lab.PrintRow("Lean request", lean.Usage);

    var b = bloated.Usage?.InputTokenCount ?? 0;
    var l = lean.Usage?.InputTokenCount ?? 0;
    if (l > 0) Console.WriteLine($"\nThe bloated request sent {(double)b / l:F1}x the input tokens for the same question.");
    Console.WriteLine("Input tokens = system prompt + chat history + tool definitions + retrieved context + the question.");
}

// 2 ── Prompt caching: identical prefix ≥ 1,024 tokens ─────────────────────────
async Task CachingAsync()
{
    string[] questions =
    [
        "What is the return window for headphones?",
        "Do Gold customers get free express shipping after a delay?",
        "How long does a refund take to reach my card?",
    ];

      Console.WriteLine("GOOD pattern: static handbook FIRST, changing question LAST\n");
    // Warm-up: the first call writes the cache. Caching is best-effort, so give it a moment.
    await baseClient.GetResponseAsync(
        [new(ChatRole.System, Lab.LongHandbook), new(ChatRole.User, "Hi")],
               new ChatOptions { MaxOutputTokens = 2000 });
    await Task.Delay(2000);
    Lab.PrintHeader();
    foreach (var q in questions)
    {
        var r = await baseClient.GetResponseAsync(
            [new(ChatRole.System, Lab.LongHandbook), new(ChatRole.User, q)],
                       new ChatOptions { MaxOutputTokens = 2000 });
        Lab.PrintRow(q[..Math.Min(q.Length, 28)], r.Usage);
        await Task.Delay(1000);
    }

    Console.WriteLine("\nBAD pattern: a timestamp at the TOP of the system prompt changes the prefix every call\n");
    Lab.PrintHeader();
    foreach (var q in questions)
    {
        var stamped = $"Current time: {DateTime.UtcNow:O}\n{Lab.LongHandbook}";
        var r = await baseClient.GetResponseAsync(
            [new(ChatRole.System, stamped), new(ChatRole.User, q)],
            new ChatOptions { MaxOutputTokens = 80 });
        Lab.PrintRow(q[..Math.Min(q.Length, 28)], r.Usage);
        await Task.Delay(1100);
    }

    Console.WriteLine("""

        Rules for cache hits:
          • The first 1,024+ tokens must be byte-for-byte identical (put static instructions first).
          • Put anything that changes (time, user name, retrieved docs) AFTER the static part.
          • Caching is automatic on supported models — no code change, just prompt structure.
          • If 'cached' shows 0 on the first good call, that's expected: the first call writes the cache.
        """);
}

// 3 ── Output tokens usually cost more than input tokens: control them ─────────
async Task OutputControlAsync()
{
    const string question = "A customer's laptop arrived late and the box was dented. What should we do?";
    const string policy = "Policy: delayed >5 days → free express on next order for Gold/Platinum. Damaged on arrival → free replacement within 7 days.";

    var free = await baseClient.GetResponseAsync([new(ChatRole.System, policy), new(ChatRole.User, question)]);

    var limited = await baseClient.GetResponseAsync(
        [new(ChatRole.System, policy + " Reply in at most 2 bullet points."), new(ChatRole.User, question)],
        new ChatOptions { MaxOutputTokens = 120 });

    var structured = await baseClient.GetResponseAsync<Lab.SupportAction>(
        [new(ChatRole.System, policy), new(ChatRole.User, question)]);

    Lab.PrintHeader();
    Lab.PrintRow("Free text", free.Usage);
    Lab.PrintRow("Instruction + MaxOutputTokens", limited.Usage);
    Lab.PrintRow("Structured output (JSON)", structured.Usage);

    Console.WriteLine($"\nStructured result → Action: {structured.Result.Action} | Replace: {structured.Result.SendReplacement} | Credit: {structured.Result.OfferExpressCredit}");
    Console.WriteLine("Typed output is shorter, cheaper AND easier for the next step (a flow, an API) to use.");
}

// 4 ── Track every call; enforce a budget per user ─────────────────────────────
async Task MeterAndBudgetAsync()
{
    var meter = new TokenMeter(dailyBudgetPerUser: 1_500);

    IChatClient client = baseClient
        .AsBuilder()
        .Use(inner => new TokenMeterChatClient(inner, meter))
        .Build();

    (string User, string Feature, string PromptVersion, string Text)[] calls =
    [
        ("priya", "triage",  "triage-v1", "Classify: my parcel is late and I'm upset."),
        ("priya", "triage",  "triage-v2", "Classify: my parcel is late and I'm upset."),
        ("rahul", "summary", "summary-v1", "Summarise: customer called 3 times about a refund for a cracked phone screen, wants escalation."),
        ("rahul", "summary", "summary-v1", "Summarise: customer says app crashes on invoices screen after update; tried reinstalling."),
        ("rahul", "summary", "summary-v1", "Write a very detailed 600-word essay on our refund policy history."),
        ("rahul", "summary", "summary-v1", "Summarise: delivery partner changed, tracking number not updating."),
    ];

    foreach (var c in calls)
    {
        var options = new ChatOptions
        {
            AdditionalProperties = new() { ["userId"] = c.User, ["feature"] = c.Feature, ["promptVersion"] = c.PromptVersion }
        };
        var system = c.PromptVersion == "triage-v1"
            ? "You are a helpful assistant. Please carefully read the customer's message and think about which category it belongs to among billing, delivery, technical and account, and explain your reasoning in detail before giving the final answer."
            : "Classify into Billing|Delivery|Technical|Account. Reply with the category only.";

        try
        {
            var r = await client.GetResponseAsync([new(ChatRole.System, system), new(ChatRole.User, c.Text)], options);
            Console.WriteLine($"✓ {c.User,-6} {c.PromptVersion,-11} → {Lab.Shorten(r.Text, 60)}");
        }
        catch (TokenBudgetExceededException ex)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"✗ {c.User,-6} {c.PromptVersion,-11} → BLOCKED: {ex.Message}");
            Console.ResetColor();
        }
    }

    meter.PrintReport();
    Console.WriteLine("\nSame idea at enterprise scale: Azure API Management AI gateway (token limits + token metrics per app/user),");
    Console.WriteLine("and Foundry tracing/monitoring in Azure Monitor.");
}

// ── Helpers ──────────────────────────────────────────────────────────────────
namespace TokenLab
{
    public static class Lab
    {
        static readonly decimal PriceIn = Price("PRICE_IN_PER_1M", 0.40m);
        static readonly decimal PriceOut = Price("PRICE_OUT_PER_1M", 1.60m);
        static readonly decimal PriceCached = Price("PRICE_CACHED_PER_1M", 0.10m);

        static decimal Price(string name, decimal fallback) =>
            decimal.TryParse(Environment.GetEnvironmentVariable(name), out var v) ? v : fallback;

        public static long? CachedTokens(UsageDetails? u)
        {
            if (u is null) return null;
            // Newer MEAI versions expose CachedInputTokenCount; older ones put it in AdditionalCounts.
            if (typeof(UsageDetails).GetProperty("CachedInputTokenCount")?.GetValue(u) is long v) return v;
            if (u.AdditionalCounts is { } extra)
                foreach (var kv in extra)
                    if (kv.Key.Contains("cached", StringComparison.OrdinalIgnoreCase)) return kv.Value;
            return null;
        }

        public static decimal Cost(UsageDetails? u)
        {
            if (u is null) return 0;
            long input = u.InputTokenCount ?? 0, output = u.OutputTokenCount ?? 0, cached = CachedTokens(u) ?? 0;
            return ((input - cached) * PriceIn + cached * PriceCached + output * PriceOut) / 1_000_000m;
        }

        public static void PrintHeader()
        {
            Console.WriteLine($"{"Request",-32}{"Input",8}{"Cached",8}{"Output",8}{"Est. USD",12}");
            Console.WriteLine(new string('─', 68));
        }

        public static void PrintRow(string label, UsageDetails? u) =>
            Console.WriteLine($"{label,-32}{u?.InputTokenCount,8}{CachedTokens(u)?.ToString() ?? "n/a",8}{u?.OutputTokenCount,8}{Cost(u),12:0.000000}");

        public static string Shorten(string s, int n) => s.Length <= n ? s.ReplaceLineEndings(" ") : s[..n].ReplaceLineEndings(" ") + "…";

        [Description("Gets the status of an order")]
        public static string GetOrderStatus([Description("Order id")] string orderId) => "Shipped, arriving 3 Dec";

        public static IList<AITool> ManyTools()
        {
            string[] names = ["GetOrderStatus", "CancelOrder", "ChangeAddress", "GetInvoice", "RequestRefund", "GetWarranty",
                              "BookTechnician", "ResetPassword", "UpdatePhone", "GetLoyaltyPoints", "ListStores", "GetStoreHours"];
            return names.Select(n => (AITool)AIFunctionFactory.Create(
                (string id, string notes) => "ok", n,
                $"{n}: performs the {n} operation for a customer. Accepts an identifier and optional free-text notes describing the request in detail.")).ToList();
        }

        public static readonly string VerbosePrompt = string.Concat(Enumerable.Repeat(
            "You are an extremely helpful, polite, friendly and professional customer support assistant for SpanKart, " +
            "a leading electronics retailer in India. Always greet the customer warmly, thank them for their patience, " +
            "apologise for any inconvenience, explain everything in great detail, and make sure the customer feels valued. ", 6));

        public static readonly string LongHandbook = BuildHandbook();

        static string BuildHandbook()
        {
            var sb = new StringBuilder("You are SpanKart's support assistant. Answer ONLY from this handbook. Be brief.\n\n# SpanKart Support Handbook\n");
            string[] sections =
            [
                "Returns: electronics within 10 days of delivery if unused and in original packaging; accessories within 30 days.",
                "Damaged on arrival: report within 7 days for a free replacement or full refund; photos of the box and product are required.",
                "Refund timelines: UPI 1-2 working days, cards 5-7 working days, net banking 3-5 working days, store credit instantly.",
                "Delivery: standard 3-6 working days; express 1-2 working days in metro cities; remote pin codes may take up to 9 days.",
                "Delays: if an order is more than 5 days late, Gold and Platinum customers receive free express shipping on their next order.",
                "Warranty: 1 year manufacturer warranty on electronics; Platinum customers get 2 years on laptops; batteries 6 months.",
                "Tiers: Standard (default), Gold (spend over ₹50,000 a year), Platinum (spend over ₹2,00,000 a year).",
                "Escalation: angry customers, legal threats, or refunds above the tier limit go to a human agent with a ticket.",
                "Privacy: never share another customer's data; verify the registered email before discussing an order.",
                "Tone: warm, concise, professional; reply in the customer's language (English, Hindi or Hinglish).",
            ];
            for (int round = 1; round <= 10; round++)
                for (int i = 0; i < sections.Length; i++)
                    sb.AppendLine($"{round}.{i + 1} {sections[i]}");
            return sb.ToString();
        }

        public sealed record SupportAction(string Action, bool SendReplacement, bool OfferExpressCredit, string CustomerMessage);
    }
}
