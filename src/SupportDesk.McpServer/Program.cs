// ─────────────────────────────────────────────────────────────────────────────
// SupportDesk CRM — exposed as an MCP server.
// Any MCP-aware client (our Agent Framework app, VS Code / GitHub Copilot,
// Copilot Studio, Claude, Foundry agents...) can discover and call these tools.
// Endpoint: http://localhost:5100/mcp
// ─────────────────────────────────────────────────────────────────────────────
using SupportDesk.McpServer;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<CrmStore>();

builder.Services
    .AddMcpServer()
    .WithHttpTransport()          // Streamable HTTP transport
    .WithTools<CrmTools>();       // every [McpServerTool] method in CrmTools

var app = builder.Build();

app.MapGet("/", () => "SupportDesk CRM MCP server. MCP endpoint: /mcp");
app.MapMcp("/mcp");

app.Run("http://localhost:5100");
