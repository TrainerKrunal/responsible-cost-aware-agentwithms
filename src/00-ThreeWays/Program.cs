// ─────────────────────────────────────────────────────────────────────────────
// Module 2 demo — "Three ways to make a decision"
// Same problem (route a customer-support ticket), solved three ways:
//   1. Declarative rules      (if/else + keywords)        → deterministic, cheap, brittle
//   2. Traditional ML (ML.NET) (learned from labelled data) → statistical, needs training data
//   3. LLM (Microsoft.Extensions.AI)  (reasoning over language) → flexible, costs tokens
// ─────────────────────────────────────────────────────────────────────────────
using System.Diagnostics;
using DotNetAI.Shared;
using Microsoft.Extensions.AI;
using Microsoft.ML;
using Microsoft.ML.Data;

string[] incomingTickets =
[
    "I was charged twice for order ORD-1002, please refund",                 // easy
    "My parcel still hasn't arrived, it's been 9 days",                        // easy
    "App crashes every time I open the invoices screen",                       // technical, but says 'invoice'!
    "mera parcel abhi tak nahi aaya, kab aayega?",                             // Hinglish
    "Great. Paid for express shipping and got it after two weeks. Brilliant.", // sarcasm
    "I can't log in after changing my phone number",                           // account
];

// ── 1. RULES ─────────────────────────────────────────────────────────────────
static string ClassifyWithRules(string text)
{
    var t = text.ToLowerInvariant();
    if (t.Contains("refund") || t.Contains("charged") || t.Contains("invoice") || t.Contains("payment")) return "Billing";
    if (t.Contains("parcel") || t.Contains("delivery") || t.Contains("shipping") || t.Contains("arrived")) return "Delivery";
    if (t.Contains("crash") || t.Contains("error") || t.Contains("bug")) return "Technical";
    if (t.Contains("login") || t.Contains("password") || t.Contains("log in")) return "Account";
    return "Unknown";
}

// ── 2. TRADITIONAL ML (ML.NET) ──────────────────────────────────────────────
var ml = new MLContext(seed: 42);
var trainingData = ml.Data.LoadFromEnumerable(TrainingData.Samples);
var pipeline = ml.Transforms.Conversion.MapValueToKey("Label", nameof(Ticket.Category))
    .Append(ml.Transforms.Text.FeaturizeText("Features", nameof(Ticket.Text)))
    .Append(ml.MulticlassClassification.Trainers.SdcaMaximumEntropy("Label", "Features"))
    .Append(ml.Transforms.Conversion.MapKeyToValue("PredictedLabel"));

var sw = Stopwatch.StartNew();
var model = pipeline.Fit(trainingData);
Console.WriteLine($"[ML.NET] trained on {TrainingData.Samples.Length} labelled tickets in {sw.ElapsedMilliseconds} ms\n");
var predictor = ml.Model.CreatePredictionEngine<Ticket, TicketPrediction>(model);

// ── 3. LLM (Microsoft.Extensions.AI, structured output) ─────────────────────
IChatClient llm = AIClient.CreateChatClient();

foreach (var ticket in incomingTickets)
{
    Console.ForegroundColor = ConsoleColor.Cyan;
    Console.WriteLine($"TICKET: {ticket}");
    Console.ResetColor();

    // Rules
    sw.Restart();
    var ruleResult = ClassifyWithRules(ticket);
    Console.WriteLine($"  Rules  → {ruleResult,-10} ({sw.Elapsed.TotalMilliseconds:F2} ms)");

    // ML.NET
    sw.Restart();
    var prediction = predictor.Predict(new Ticket { Text = ticket });
    Console.WriteLine($"  ML.NET → {prediction.Category,-10} (confidence {prediction.Score.Max():P0}, {sw.Elapsed.TotalMilliseconds:F2} ms)");

    // LLM — GetResponseAsync<T> asks the model for JSON matching the C# type
    sw.Restart();
    var llmResult = await llm.GetResponseAsync<LlmClassification>(
        $"""
         Classify this customer-support ticket.
         Category must be one of: Billing, Delivery, Technical, Account.
         Priority must be one of: Low, Medium, High.
         Ticket: "{ticket}"
         """);
    var c = llmResult.Result;
    Console.WriteLine($"  LLM    → {c.Category,-10} (sentiment {c.Sentiment}, priority {c.Priority}, {sw.ElapsedMilliseconds} ms)");
    Console.ForegroundColor = ConsoleColor.DarkGray;
    Console.WriteLine($"           why: {c.Reasoning}");
    Console.ResetColor();
    Console.WriteLine();
}

Console.WriteLine("Takeaway: rules are instant but brittle, ML needs labelled data, LLMs understand language but cost latency + tokens.");
Console.WriteLine("Enterprise systems combine all three — that's exactly what the SupportDesk demo does.");

// ── Types ────────────────────────────────────────────────────────────────────
public sealed class Ticket
{
    public string Text { get; set; } = "";
    public string Category { get; set; } = "";
}

public sealed class TicketPrediction
{
    [ColumnName("PredictedLabel")] public string Category { get; set; } = "";
    public float[] Score { get; set; } = [];
}

public sealed record LlmClassification(string Category, string Sentiment, string Priority, string Reasoning);

static class TrainingData
{
    public static readonly Ticket[] Samples =
    [
        new() { Text = "I was charged twice this month", Category = "Billing" },
        new() { Text = "Please refund my last payment", Category = "Billing" },
        new() { Text = "Wrong amount on my invoice", Category = "Billing" },
        new() { Text = "My card was debited but order failed", Category = "Billing" },
        new() { Text = "How do I get a refund for a cancelled order", Category = "Billing" },
        new() { Text = "GST missing on the bill", Category = "Billing" },
        new() { Text = "Payment deducted twice from bank account", Category = "Billing" },
        new() { Text = "Need a copy of my invoice for accounts", Category = "Billing" },

        new() { Text = "Where is my order, it has not arrived", Category = "Delivery" },
        new() { Text = "Package delayed for a week", Category = "Delivery" },
        new() { Text = "Courier marked delivered but I did not receive it", Category = "Delivery" },
        new() { Text = "Can I change my delivery address", Category = "Delivery" },
        new() { Text = "Tracking number is not working", Category = "Delivery" },
        new() { Text = "Shipment stuck in transit", Category = "Delivery" },
        new() { Text = "Received a damaged parcel", Category = "Delivery" },
        new() { Text = "Express shipping took too long", Category = "Delivery" },

        new() { Text = "The app crashes on startup", Category = "Technical" },
        new() { Text = "Getting error 500 on checkout page", Category = "Technical" },
        new() { Text = "Website is very slow today", Category = "Technical" },
        new() { Text = "Notifications are not working on Android", Category = "Technical" },
        new() { Text = "The page freezes when I click submit", Category = "Technical" },
        new() { Text = "Bug in the search feature", Category = "Technical" },
        new() { Text = "Images are not loading in the app", Category = "Technical" },
        new() { Text = "App shows blank screen after update", Category = "Technical" },

        new() { Text = "I forgot my password", Category = "Account" },
        new() { Text = "Cannot log in to my account", Category = "Account" },
        new() { Text = "Please delete my account", Category = "Account" },
        new() { Text = "OTP not received for login", Category = "Account" },
        new() { Text = "How do I change my registered email", Category = "Account" },
        new() { Text = "My account is locked", Category = "Account" },
        new() { Text = "Update phone number on profile", Category = "Account" },
        new() { Text = "Two factor authentication issue", Category = "Account" },
    ];
}
