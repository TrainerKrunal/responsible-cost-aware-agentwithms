using System.ComponentModel;

namespace SupportDesk.Api.Tools;

public sealed record RefundDecision(string Decision, string? RefundId, string? ApprovalId, string Message);

/// <summary>
/// The LLM decides WHEN a refund is appropriate; deterministic C# rules decide WHETHER it's allowed.
/// Above the tier limit, a HUMAN decides (ApprovalQueue). Money movement is never left to a model alone.
/// </summary>
public sealed class RefundTools(ApprovalQueue approvals, ILogger<RefundTools> logger)
{
    private static readonly Dictionary<string, decimal> AutoApproveLimitByTier = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Standard"] = 5_000m,
        ["Gold"] = 20_000m,
        ["Platinum"] = 50_000m,
    };

    [Description("Requests a refund for an order. Company approval rules are applied automatically and the decision is returned.")]
    public RefundDecision RequestRefund(
        [Description("Order id, e.g. ORD-1002")] string orderId,
        [Description("Refund amount in INR")] decimal amountInr,
        [Description("Customer tier from the CRM: Standard, Gold or Platinum")] string customerTier,
        [Description("Reason for the refund")] string reason)
    {
        logger.LogInformation("RequestRefund {OrderId} ₹{Amount} tier={Tier} reason={Reason}", orderId, amountInr, customerTier, reason);

        if (amountInr <= 0)
            return new("Rejected", null, null, "Refund amount must be greater than zero.");

        var limit = AutoApproveLimitByTier.GetValueOrDefault(customerTier, 5_000m);

        if (amountInr <= limit)
            return new("Approved", $"RF-{Random.Shared.Next(100000, 999999)}", null,
                $"Refund of ₹{amountInr:N0} approved. Amount will reach the original payment method in 5-7 working days.");

        var pending = approvals.Submit(orderId, amountInr, customerTier, reason);
        return new("PendingApproval", null, pending.ApprovalId,
            $"₹{amountInr:N0} exceeds the ₹{limit:N0} auto-approval limit for {customerTier} customers. " +
            $"A supervisor will review it within 24 hours. Reference: {pending.ApprovalId}.");
    }

    [Description("Checks the status of a refund that was sent for supervisor approval, using its APR- reference.")]
    public string CheckRefundApproval([Description("Approval reference, e.g. APR-7001")] string approvalId)
    {
        var item = approvals.Get(approvalId);
        return item is null
            ? $"No approval found with reference {approvalId}."
            : item.Status switch
            {
                "Approved" => $"{item.ApprovalId}: APPROVED by {item.DecidedBy}. Refund {item.RefundId} of ₹{item.AmountInr:N0} will reach the customer in 5-7 working days.",
                "Rejected" => $"{item.ApprovalId}: REJECTED by {item.DecidedBy}. Reason: {item.Note ?? "not given"}.",
                _ => $"{item.ApprovalId}: still pending supervisor review (requested {item.RequestedAt:g} UTC)."
            };
    }
}
