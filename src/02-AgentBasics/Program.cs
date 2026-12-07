// ─────────────────────────────────────────────────────────────────────────────
// Module 3 + 4 demo — Microsoft Agent Framework building blocks
// Run:  dotnet run -- 1   (or 2..6)
// Demo 5 needs SupportDesk.McpServer running on http://localhost:5100
// ─────────────────────────────────────────────────────────────────────────────
using System.ComponentModel;
using DotNetAI.Shared;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;

IChatClient chatClient = AIClient.CreateChatClient();
Console.WriteLine($"Provider: {AIClient.Provider} | Model: {AIClient.Model}\n");

var choice = args.FirstOrDefault() ?? Menu();
switch (choice)
{
    case "1": await FirstAgentAsync(); break;
    case "2": await SessionsAsync(); break;
    case "3": await ToolsAsync(); break;
    case "4": await AgentAsToolAsync(); break;
    case "5": await McpToolsAsync(); break;
    case "6": await HumanApprovalAsync(); break;
    default: Console.WriteLine("Pick 1-6"); break;
}

static string Menu()
{
    Console.WriteLine("""
        1. First agent (instructions + RunAsync / RunStreamingAsync)
        2. Sessions (multi-turn memory)
        3. Agent with tools
        4. Agent-as-a-tool (multi-agent)
        5. Agent + MCP server tools
        6. Human-in-the-loop: tool needs approval before it runs
        """);
    Console.Write("Choose: ");
    return Console.ReadLine() ?? "1";
}

// 1 ── An agent = model + instructions (+ tools, memory) ───────────────────────
async Task FirstAgentAsync()
{
    AIAgent agent = new ChatClientAgent(
        chatClient,
        name: "Mentor",
        instructions: "You are a friendly .NET mentor. Explain things with short C# analogies.");

    Console.WriteLine(await agent.RunAsync("What's the difference between a chatbot and an agent?"));

    Console.WriteLine("\n--- streaming ---");
    await foreach (var update in agent.RunStreamingAsync("Now say it in one line for a slide."))
        Console.Write(update);
    Console.WriteLine();
}

// 2 ── Sessions: the agent keeps conversation state for you ────────────────────
async Task SessionsAsync()
{
    AIAgent agent = new ChatClientAgent(chatClient,
        name: "Concierge",
        instructions: "You are a helpful support concierge. Be brief.");

    AgentSession session = await agent.CreateSessionAsync();

    Console.WriteLine(await agent.RunAsync("Hi, I'm Priya from Pune. My order is ORD-1001.", session));
    Console.WriteLine(await agent.RunAsync("Which city am I from, and what's my order number?", session));

    // New session = new conversation, nothing remembered
    AgentSession fresh = await agent.CreateSessionAsync();
    Console.WriteLine(await agent.RunAsync("What's my order number?", fresh));
}

// 3 ── Tools: plain C# methods, described for the model ────────────────────────
async Task ToolsAsync()
{
    AIAgent agent = new ChatClientAgent(chatClient,
        name: "OrderAssistant",
        instructions: "You help customers with orders. Always use tools for facts; never guess.",
        tools:
        [
            AIFunctionFactory.Create(DemoTools.GetOrderStatus),
            AIFunctionFactory.Create(DemoTools.GetRefundPolicy)
        ]);

    Console.WriteLine(await agent.RunAsync(
        "ORD-1002 was delivered on 25 Nov. Can I still return it today? Today is 2 Dec 2026."));
}

// 4 ── Multi-agent: a specialist agent becomes a tool of a coordinator ─────────
async Task AgentAsToolAsync()
{
    AIAgent policyExpert = new ChatClientAgent(chatClient,
        name: "PolicyExpert",
        description: "Answers questions about refund, return and warranty policy.",
        instructions: "You are the policy expert. Answer only from the policy tool.",
        tools: [AIFunctionFactory.Create(DemoTools.GetRefundPolicy)]);

    AIAgent translator = new ChatClientAgent(chatClient,
        name: "HindiTranslator",
        description: "Translates English text to simple Hindi.",
        instructions: "Translate the given text to simple, polite Hindi (Devanagari).");

    AIAgent coordinator = new ChatClientAgent(chatClient,
        name: "Coordinator",
        instructions: "You coordinate specialists. Use PolicyExpert for policy facts and HindiTranslator when the user wants Hindi.",
        tools: [policyExpert.AsAIFunction(), translator.AsAIFunction()]);

    Console.WriteLine(await coordinator.RunAsync(
        "What is your return window for electronics? Please reply in Hindi."));
}

// 5 ── MCP: discover tools from ANY MCP server at runtime ──────────────────────
async Task McpToolsAsync()
{
    await using McpClient mcp = await McpClient.CreateAsync(
        new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri("http://localhost:5100/mcp")
        }));

    IList<McpClientTool> mcpTools = await mcp.ListToolsAsync();
    Console.WriteLine("Discovered MCP tools:");
    foreach (var t in mcpTools) Console.WriteLine($"  • {t.Name}: {t.Description}");
    Console.WriteLine();

    // McpClientTool IS an AIFunction → hand it straight to the agent
    AIAgent agent = new ChatClientAgent(chatClient,
        name: "CrmAgent",
        instructions: "You are a support agent with CRM access. Use tools for every fact.",
        tools: [.. mcpTools]);

    Console.WriteLine(await agent.RunAsync(
        "I'm priya@contoso.in. What's the status of my latest order and which courier has it?"));
}

// 6 ── Human-in-the-loop: the agent can PROPOSE an action, a human must APPROVE it ──
async Task HumanApprovalAsync()
{
    // Reading data is safe → normal tool. Giving money away is not → wrap it in ApprovalRequiredAIFunction.
    AIFunction issueCredit = new ApprovalRequiredAIFunction(AIFunctionFactory.Create(DemoTools.IssueStoreCredit));

    AIAgent agent = new ChatClientAgent(chatClient,
        name: "RetentionAgent",
        instructions: "You help unhappy customers. Use GetOrderStatus for facts. " +
                      "If an order is late and the customer asks for compensation, call IssueStoreCredit right away with ₹500. " +
                      "Do not ask the customer to confirm first: the system sends every credit to a human for approval.",
        tools: [AIFunctionFactory.Create(DemoTools.GetOrderStatus), issueCredit]);

    AgentSession session = await agent.CreateSessionAsync();
    AgentResponse response = await agent.RunAsync(
            "My order ORD-1001 is late again. This is the third time. Please give me store credit as compensation.", session);

    // The run STOPS before the risky tool executes and hands us approval requests instead.
    var requests = PendingApprovals(response);
    while (requests.Count > 0)
    {
        List<ChatMessage> answers = [];
        foreach (var request in requests)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
                        var call = request.ToolCall as FunctionCallContent;
            Console.WriteLine($"\nAPPROVAL NEEDED → {call?.Name ?? request.ToolCall.ToString()}({string.Join(", ", call?.Arguments ?? new Dictionary<string, object?>())})");            Console.ResetColor();
            Console.Write("Approve? (y/n): ");
            bool approved = Console.ReadLine()?.Trim().Equals("y", StringComparison.OrdinalIgnoreCase) == true;
            Console.WriteLine($"  audit: {(approved ? "APPROVED" : "REJECTED")} by {Environment.UserName} at {DateTime.Now:T}");
            answers.Add(new ChatMessage(ChatRole.User, [request.CreateResponse(approved)]));
        }
        response = await agent.RunAsync(answers, session);
        requests = PendingApprovals(response);
    }

    Console.WriteLine($"\nAgent: {response}");

        static List<ToolApprovalRequestContent> PendingApprovals(AgentResponse r) =>
        r.Messages.SelectMany(m => m.Contents).OfType<ToolApprovalRequestContent>().ToList();
}

static class DemoTools
{
    [Description("Gets the status and delivery date of an order")]
    public static string GetOrderStatus([Description("Order id, e.g. ORD-1001")] string orderId) =>
        orderId.ToUpperInvariant() switch
        {
            "ORD-1001" => "Shipped on 28 Nov 2026, expected 3 Dec 2026",
            "ORD-1002" => "Delivered on 25 Nov 2026. Category: Electronics accessories",
            _ => "Order not found"
        };

    [Description("Issues store credit to a customer as goodwill compensation. Requires human approval.")]
    public static string IssueStoreCredit(
        [Description("Order id")] string orderId,
        [Description("Amount in INR, max 1000")] int amountInr) =>
        $"Store credit of ₹{amountInr} issued for {orderId}. Credit id SC-{Random.Shared.Next(1000, 9999)}.";

    [Description("Returns the official refund and return policy text")]
    public static string GetRefundPolicy() =>
        "Electronics: returnable within 10 days of delivery if unused. " +
        "Accessories: 30 days. Refunds above ₹20,000 need manager approval. " +
        "Damaged-on-arrival items: free replacement within 7 days.";
}
