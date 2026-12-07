// ─────────────────────────────────────────────────────────────────────────────
// Module 5 — AI-Powered Customer Support System
// ASP.NET Core + Microsoft.Extensions.AI + Microsoft Agent Framework + MCP
//
//   Browser ──► /api/chat ──► SupportConcierge (triage agent)
//                               ├─► OrdersAgent      ──► MCP: CRM tools
//                               ├─► BillingAgent     ──► RefundTools (business RULES) + policy KB
//                               ├─► TechSupportAgent ──► policy KB
//                               └─► create_support_ticket (MCP) for human hand-off
//   Supervisor ──► /supervisor.html ──► /api/approvals  (human-in-the-loop for refunds above the limit)
// ─────────────────────────────────────────────────────────────────────────────
using System.Collections.Concurrent;
using DotNetAI.Shared;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;
using SupportDesk.Api.Agents;
using SupportDesk.Api.Tools;

var builder = WebApplication.CreateBuilder(args);

// 1. One IChatClient for the whole app, with an MEAI middleware pipeline
builder.Services
    .AddChatClient(_ => AIClient.CreateChatClient())
    .UseOpenTelemetry(sourceName: "SupportDesk")   // traces + token metrics (plug in any OTel exporter)
    .UseLogging();                                  // logs every request/response to the model

builder.Services.AddSingleton<PolicyKnowledgeBase>();
builder.Services.AddSingleton<ApprovalQueue>();
builder.Services.AddSingleton<RefundTools>();

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

// 2. Connect to the CRM over MCP (tools are discovered, not hard-coded)
var mcpUrl = app.Configuration["Crm:McpUrl"] ?? "http://localhost:5100/mcp";
IList<AITool> crmTools = [];
McpClient? mcp = null;
try
{
    mcp = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions { Endpoint = new Uri(mcpUrl) }));
    crmTools = [.. await mcp.ListToolsAsync()];
    app.Logger.LogInformation("Connected to CRM MCP server. Tools: {Tools}", string.Join(", ", crmTools.Select(t => t.Name)));
}
catch (Exception ex)
{
    app.Logger.LogWarning("CRM MCP server not reachable at {Url} ({Message}). Running without CRM tools.", mcpUrl, ex.Message);
}

// 3. Build the agent team
AIAgent concierge = SupportAgents.CreateConcierge(
    app.Services.GetRequiredService<IChatClient>(),
    crmTools,
    app.Services.GetRequiredService<PolicyKnowledgeBase>(),
    app.Services.GetRequiredService<RefundTools>());

// 4. Conversation sessions (in-memory for the demo — use Redis/Cosmos DB in production)
var sessions = new ConcurrentDictionary<string, AgentSession>();

app.MapPost("/api/chat", async (ChatRequest request, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Message))
        return Results.BadRequest("Message is required.");

    var sessionId = string.IsNullOrWhiteSpace(request.SessionId) ? Guid.NewGuid().ToString("N") : request.SessionId;
    if (!sessions.TryGetValue(sessionId, out var session))
    {
        session = await concierge.CreateSessionAsync(ct);
        sessions[sessionId] = session;
    }

    var response = await concierge.RunAsync(request.Message, session, cancellationToken: ct);

    // Which specialists / tools did the concierge use? (great for the live demo + auditing)
    var toolsUsed = response.Messages
        .SelectMany(m => m.Contents)
        .OfType<FunctionCallContent>()
        .Select(c => c.Name)
        .Distinct()
        .ToArray();

    // Token usage per turn: show it, log it, bill it
    var usage = response.Usage;
    app.Logger.LogInformation("TOKENS session={Session} in={In} out={Out}", sessionId, usage?.InputTokenCount, usage?.OutputTokenCount);

    return Results.Ok(new ChatReply(sessionId, response.Text, toolsUsed, usage?.InputTokenCount, usage?.OutputTokenCount));
});

// 5. Human-in-the-loop: supervisor approval endpoints (UI: /supervisor.html)
var approvals = app.Services.GetRequiredService<ApprovalQueue>();
app.MapGet("/api/approvals", () => approvals.All());
app.MapPost("/api/approvals/{id}/approve", (string id, Decision d) =>
    approvals.Decide(id, true, d.By ?? "supervisor", d.Note) is { } r ? Results.Ok(r) : Results.NotFound());
app.MapPost("/api/approvals/{id}/reject", (string id, Decision d) =>
    approvals.Decide(id, false, d.By ?? "supervisor", d.Note) is { } r ? Results.Ok(r) : Results.NotFound());

app.MapGet("/api/health", () => Results.Ok(new
{
    provider = AIClient.Provider,
    model = AIClient.Model,
    crmConnected = mcp is not null,
    crmTools = crmTools.Select(t => t.Name)
}));

app.Lifetime.ApplicationStopping.Register(() => mcp?.DisposeAsync().AsTask().GetAwaiter().GetResult());

app.Run("http://localhost:5200");

public sealed record ChatRequest(string? SessionId, string Message);
public sealed record ChatReply(string SessionId, string Reply, string[] ToolsUsed, long? InputTokens, long? OutputTokens);
public sealed record Decision(string? By, string? Note);
