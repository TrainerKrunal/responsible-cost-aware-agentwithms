using System.ComponentModel;

namespace SupportDesk.Api.Tools;

/// <summary>
/// Tiny keyword "retriever" so the demo has zero extra infrastructure.
/// In production, replace with RAG: Microsoft.Extensions.VectorData + an embedding model +
/// Azure AI Search / PostgreSQL pgvector / Cosmos DB / Qdrant — the tool signature stays the same.
/// </summary>
public sealed class PolicyKnowledgeBase
{
    private sealed record Doc(string Title, string Content, string[] Keywords);

    private static readonly Doc[] Docs =
    [
        new("Return & refund policy",
            "Electronics (phones, laptops, headphones): returnable within 10 days of delivery if unused and in original packaging. " +
            "Accessories (cables, cases, hubs, sleeves): returnable within 30 days. " +
            "Damaged or defective on arrival: free replacement or full refund if reported within 7 days of delivery. " +
            "Duplicate charges are always refunded in full.",
            ["refund", "return", "money back", "charged", "twice", "duplicate", "damaged", "defective", "cracked", "broken", "replacement"]),

        new("Delivery policy",
            "Standard delivery: 3-6 working days. Express: 1-2 working days in metro cities. " +
            "If an order is delayed more than 5 days beyond the estimate, Gold and Platinum customers get free express shipping on their next order.",
            ["delivery", "shipping", "late", "delayed", "courier", "tracking", "express", "parcel"]),

        new("Warranty",
            "All electronics carry a 1-year manufacturer warranty. Platinum customers get an extended 2-year warranty on laptops.",
            ["warranty", "repair", "guarantee"]),

        new("App troubleshooting",
            "1) Update the SpanKart app to the latest version. 2) Clear the app cache (Settings > Apps > SpanKart > Storage > Clear cache). " +
            "3) Log out and log in again. 4) If the invoices screen crashes, open invoices from the website as a workaround while we fix it.",
            ["app", "crash", "crashes", "freeze", "slow", "error", "bug", "invoice screen", "blank"]),

        new("Login & account help",
            "Forgot password: use 'Forgot password' on the login page; reset link is valid for 30 minutes. " +
            "Changed phone number: OTP will go to the old number — verify via registered email, then update the number under Profile. " +
            "Locked account: auto-unlocks after 30 minutes.",
            ["login", "log in", "password", "otp", "phone number", "locked", "account", "email"]),
    ];

    [Description("Searches the company knowledge base (refund/return policy, delivery policy, warranty, app troubleshooting, login help).")]
    public string SearchPolicies([Description("What to search for, e.g. 'return window for headphones'")] string query)
    {
        var q = query.ToLowerInvariant();
        var hits = Docs
            .Select(d => (Doc: d, Score: d.Keywords.Count(k => q.Contains(k))))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .Take(2)
            .Select(x => $"## {x.Doc.Title}\n{x.Doc.Content}")
            .ToList();

        return hits.Count > 0
            ? string.Join("\n\n", hits)
            : "No matching policy found. Available topics: " + string.Join(", ", Docs.Select(d => d.Title));
    }
}
