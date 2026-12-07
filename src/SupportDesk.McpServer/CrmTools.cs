using System.ComponentModel;
using ModelContextProtocol.Server;

namespace SupportDesk.McpServer;

/// <summary>
/// MCP tools. The [Description] text is what the LLM reads to decide WHEN to call a tool,
/// so write it like documentation for a new teammate.
/// </summary>
[McpServerToolType]
public sealed class CrmTools(CrmStore store, ILogger<CrmTools> logger)
{
    [McpServerTool(Name = "get_customer_profile", ReadOnly = true)]
    [Description("Looks up a customer by email. Returns name, tier (Standard/Gold/Platinum), city and customer-since date.")]
    public Customer? GetCustomerProfile([Description("Customer email address")] string email)
    {
        logger.LogInformation("MCP get_customer_profile({Email})", email);
        return store.FindCustomer(email);
    }

    [McpServerTool(Name = "list_recent_orders", ReadOnly = true)]
    [Description("Lists the most recent orders for a customer email, newest first.")]
    public IReadOnlyList<Order> ListRecentOrders([Description("Customer email address")] string email)
    {
        logger.LogInformation("MCP list_recent_orders({Email})", email);
        return store.OrdersFor(email);
    }

    [McpServerTool(Name = "get_order_status", ReadOnly = true)]
    [Description("Gets full status of one order: items, amount in INR, status, courier and tracking number.")]
    public Order? GetOrderStatus([Description("Order id, e.g. ORD-1001")] string orderId)
    {
        logger.LogInformation("MCP get_order_status({OrderId})", orderId);
        return store.FindOrder(orderId);
    }

    [McpServerTool(Name = "create_support_ticket")]
    [Description("Creates a support ticket for a human agent. Use when the issue can't be resolved automatically or needs approval.")]
    public SupportTicket CreateSupportTicket(
        [Description("Customer email address")] string email,
        [Description("One of: Billing, Delivery, Technical, Account")] string category,
        [Description("One of: Low, Medium, High")] string priority,
        [Description("Short summary of the problem and what has been tried")] string summary)
    {
        logger.LogInformation("MCP create_support_ticket({Email}, {Category}, {Priority})", email, category, priority);
        return store.CreateTicket(email, category, priority, summary);
    }
}
