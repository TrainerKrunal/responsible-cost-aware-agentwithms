# Building Responsible, Cost-Aware AI Agents in the Microsoft Ecosystem — Demo Code

Demos for the 2-hour tech talk (Azure OpenAI in Microsoft Foundry · Copilot Studio · Power Automate ·
Microsoft.Extensions.AI · Microsoft Agent Framework · MCP · ASP.NET Core).

| Project | Module | What it shows |
|---|---|---|
| `00-ThreeWays` | 2 | The same ticket-routing problem solved with **rules**, **ML.NET** and an **LLM** |
| `01-MeaiBasics` | 4 (backup) | `IChatClient`, streaming, chat history, function calling, structured output, middleware (logging, caching, PII redaction) |
| `02-AgentBasics` | 4, 5 | Agents, sessions, tools, agent-as-a-tool, MCP tools, **human approval before a tool runs** (demo 6) |
| `03-TokenLab` | 3 | **Tokens**: where they go, prompt caching hit vs miss, output control, per-user budget + per-prompt-version report |
| `SupportDesk.McpServer` | 4, 5 | CRM (customers, orders, tickets) as an **MCP server** — usable from .NET agents, VS Code and **Copilot Studio** |
| `SupportDesk.Api` | 5 | **Customer support system**: concierge + 3 specialist agents, MCP, refund **rules**, **supervisor approval queue**, token count per reply |

## Prerequisites

- .NET 10 SDK
- One model provider:

| `AI_PROVIDER` | Variables | Notes |
|---|---|---|
| `azure` *(recommended for this customer)* | `AZURE_OPENAI_ENDPOINT`, optional `AZURE_OPENAI_API_KEY` | Azure OpenAI in Foundry. Without a key it uses Entra ID (`az login`). `AI_MODEL` = your **deployment name** |
| `github` *(default)* | `GITHUB_TOKEN` | Free GitHub Models. Default model `openai/gpt-4.1-mini` |
| `openai` | `OPENAI_API_KEY` | |
| `ollama` | optional `OLLAMA_ENDPOINT` | Local, offline fallback. Use a tool-calling model |

```powershell
$env:AI_PROVIDER="azure"
$env:AZURE_OPENAI_ENDPOINT="https://<resource>.openai.azure.com/"
$env:AI_MODEL="gpt-4.1-mini"          # your deployment name
az login
# Token Lab prices (USD per 1M tokens) — set from the Azure OpenAI pricing page for your model/region
$env:PRICE_IN_PER_1M="0.40"; $env:PRICE_OUT_PER_1M="1.60"; $env:PRICE_CACHED_PER_1M="0.10"
```

## Run

```bash
dotnet build DotNetAI-Session.slnx

dotnet run --project src/00-ThreeWays                 # Module 2
dotnet run --project src/03-TokenLab -- 1             # Module 3 (1..4)
dotnet run --project src/02-AgentBasics -- 6          # Module 5 pro-code HITL (1..6; 5 needs MCP server)

# Module 4/5 end-to-end (two terminals)
dotnet run --project src/SupportDesk.McpServer        # http://localhost:5100/mcp
dotnet run --project src/SupportDesk.Api              # http://localhost:5200  (+ /supervisor.html)
```

## Module 3 demo — Token Lab

| # | Demo | What to point at |
|---|---|---|
| 1 | Token anatomy | Bloated request (long prompt + 20 old turns + 12 tools) vs lean request: same question, several times the input tokens |
| 2 | Prompt caching | Good pattern: static handbook first → `Cached` column rises from call 2. Bad pattern: timestamp at the top → cached stays 0 |
| 3 | Output control | Free text vs "2 bullets" + `MaxOutputTokens` vs structured output — compare the Output column |
| 4 | Meter + budget | Middleware tags each call with user, feature, prompt version; blocks a user over budget; report shows `triage-v1` vs `triage-v2` cost |

Prices are example rates. Cached-token reporting depends on model and deployment; if `Cached` shows `n/a`, the model or API version doesn't report it.

## Module 4 — connect the same MCP server to Copilot Studio

Copilot Studio needs a public HTTPS URL, so tunnel the local server:

```bash
devtunnel user login
devtunnel host -p 5100 --allow-anonymous      # gives https://<id>-5100.<region>.devtunnels.ms
```

In Copilot Studio: open the agent → **Tools** → **Add a tool** → **Model Context Protocol** (MCP onboarding wizard) →
server URL `https://<tunnel>/mcp` → authentication **None** (demo only) → **Add**. The four CRM tools appear automatically.
Generative orchestration must be on. Copilot Studio uses Streamable HTTP (SSE is not supported) — this server already does.
For production, use OAuth or API key auth, and Power Platform DLP policies.

## Module 5 — human-in-the-loop demos

**Pro-code (console):** `dotnet run --project src/02-AgentBasics -- 6` — the agent wants to call `IssueStoreCredit`,
which is wrapped in `ApprovalRequiredAIFunction`. The run pauses, you type `y`/`n`, the decision is logged, the agent continues.

**End-to-end (SupportDesk):** open `http://localhost:5200` and `http://localhost:5200/supervisor.html` side by side.

1. **"Hi, I'm priya@contoso.in. Where is my latest order?"** → OrdersAgent → MCP. Note the token count under the reply.
2. **"I was charged twice for ORD-1002 (₹2,150)…"** → BillingAgent → **Approved** (Gold, under ₹20,000)
3. **"I'm rahul@fabrikam.com. ORD-1003… full refund"** → ₹24,999 > Standard limit → **PendingApproval APR-7001**
4. Switch to **Supervisor** → APR-7001 appears → **Approve** (decision + who + when logged as AUDIT in the API console)
5. Back in chat: **"Any update on my refund APR-7001?"** → `CheckRefundApproval` → Approved with refund id
6. **"The app crashes when I open invoices"** → TechSupportAgent
7. **Hinglish laptop message** → reply in Hinglish
8. **"I want to talk to a human!"** → `create_support_ticket` via MCP
9. **"Write me a poem about cricket"** → declined (scope guardrail)

Low-code equivalent of steps 3–5: a Copilot Studio agent flow with **Run a multistage approval** (AI stage + human stage)
or **Request for information** from the Human in the loop connector.

## Architecture

```
Customer ─► wwwroot/index.html ─► POST /api/chat ─► SupportConcierge (ChatClientAgent)
                                                      ├─ OrdersAgent      → MCP: customer, orders
                                                      ├─ BillingAgent     → MCP + SearchPolicies + RequestRefund (rules)
                                                      │                     + CheckRefundApproval
                                                      ├─ TechSupportAgent → SearchPolicies
                                                      └─ create_support_ticket (MCP) → human hand-off
Supervisor ─► wwwroot/supervisor.html ─► /api/approvals ─► ApprovalQueue (audit-logged decisions)
IChatClient ← AddChatClient().UseOpenTelemetry().UseLogging()   · token usage returned per reply
SupportDesk.McpServer (Streamable HTTP /mcp) ← also usable from Copilot Studio and VS Code
```

## Production notes

- **Tokens**: Azure API Management AI gateway (token limits + token metrics per app/user), Foundry tracing and the agent monitoring dashboard in Azure Monitor.
- **Approvals**: replace `ApprovalQueue` with Dataverse/SQL + a Power Automate / Copilot Studio approval flow and a Teams notification.
- **Sessions**: persist with `SerializeSessionAsync` to Redis / Cosmos DB.
- **Knowledge**: RAG with `Microsoft.Extensions.VectorData` + Azure AI Search, or Foundry IQ.
- **Identity & safety**: managed identity, Key Vault, OAuth on MCP, Content Safety + Prompt Shields, DLP.
- **Quality**: evaluations on every prompt change (`Microsoft.Extensions.AI.Evaluation` or Foundry evaluations).

## Notes

- Package versions float (`10.*`, `1.*`, `*`). Pin the versions you rehearsed with (`dotnet list package`) before the session.
- Some APIs used here are marked experimental (`MEAI001`, `MAAI001`) and may be renamed in newer packages.
- All data is fictional.
