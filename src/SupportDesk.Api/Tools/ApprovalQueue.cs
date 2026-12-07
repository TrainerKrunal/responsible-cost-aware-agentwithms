using System.Collections.Concurrent;

namespace SupportDesk.Api.Tools;

public sealed record PendingRefund(
    string ApprovalId, string OrderId, decimal AmountInr, string CustomerTier, string Reason,
    string Status, DateTimeOffset RequestedAt, string? DecidedBy = null, DateTimeOffset? DecidedAt = null,
    string? Note = null, string? RefundId = null);

/// <summary>
/// Human-in-the-loop queue. Refunds above the auto-approval limit wait here until a supervisor
/// approves or rejects them (wwwroot/supervisor.html). Every decision is logged for audit.
/// In production: Dataverse / SQL table + a Power Automate or Copilot Studio approval flow + Teams notification.
/// </summary>
public sealed class ApprovalQueue(ILogger<ApprovalQueue> logger)
{
    private readonly ConcurrentDictionary<string, PendingRefund> _items = new();
    private int _seq = 7000;

    public PendingRefund Submit(string orderId, decimal amountInr, string tier, string reason)
    {
        var item = new PendingRefund($"APR-{Interlocked.Increment(ref _seq)}", orderId, amountInr, tier, reason, "Pending", DateTimeOffset.UtcNow);
        _items[item.ApprovalId] = item;
        logger.LogWarning("AUDIT approval requested {Id} {Order} ₹{Amount} tier={Tier}", item.ApprovalId, orderId, amountInr, tier);
        return item;
    }

    public PendingRefund? Get(string approvalId) =>
        _items.TryGetValue(approvalId.Trim().ToUpperInvariant(), out var item) ? item : null;

    public IReadOnlyList<PendingRefund> All() => _items.Values.OrderByDescending(i => i.RequestedAt).ToList();

    public PendingRefund? Decide(string approvalId, bool approve, string decidedBy, string? note)
    {
        if (!_items.TryGetValue(approvalId, out var item) || item.Status != "Pending") return null;

        var decided = item with
        {
            Status = approve ? "Approved" : "Rejected",
            DecidedBy = decidedBy,
            DecidedAt = DateTimeOffset.UtcNow,
            Note = note,
            RefundId = approve ? $"RF-{Random.Shared.Next(100000, 999999)}" : null
        };
        _items[approvalId] = decided;
        logger.LogWarning("AUDIT approval {Id} {Status} by {By} note={Note}", approvalId, decided.Status, decidedBy, note);
        return decided;
    }
}
