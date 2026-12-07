using System.Collections.Concurrent;

namespace SupportDesk.McpServer;

public sealed record Customer(string Email, string Name, string Tier, string City, DateOnly CustomerSince);

public sealed record Order(
    string OrderId, string CustomerEmail, DateOnly OrderedOn, string[] Items,
    decimal AmountInr, string Status, string? Courier, string? TrackingNumber);

public sealed record SupportTicket(
    string TicketId, string Email, string Category, string Priority, string Summary, DateTimeOffset CreatedAt);

/// <summary>In-memory stand-in for a real CRM / ERP / database.</summary>
public sealed class CrmStore
{
    private readonly List<Customer> _customers =
    [
        new("priya@contoso.in",   "Priya Sharma", "Gold",     "Pune",      new DateOnly(2021, 3, 14)),
        new("rahul@fabrikam.com", "Rahul Mehta",  "Standard", "Ahmedabad", new DateOnly(2024, 8, 2)),
        new("anita@northwind.in", "Anita Rao",    "Platinum", "Bengaluru", new DateOnly(2019, 11, 20)),
    ];

    private readonly List<Order> _orders =
    [
        new("ORD-1001", "priya@contoso.in",   new DateOnly(2026, 11, 27), ["Noise-cancelling headphones"], 8_499m,  "Shipped",   "BlueDart",  "7788123"),
        new("ORD-1002", "priya@contoso.in",   new DateOnly(2026, 11, 20), ["USB-C hub", "HDMI cable"],     2_150m,  "Delivered", "Delhivery", "DL55001"),
        new("ORD-1003", "rahul@fabrikam.com", new DateOnly(2026, 11, 22), ["Smartphone 128GB"],            24_999m, "Delivered", "BlueDart",  "7788990"),
        new("ORD-1004", "rahul@fabrikam.com", new DateOnly(2026, 11, 30), ["Phone case"],                  699m,    "Processing", null,       null),
        new("ORD-1005", "anita@northwind.in", new DateOnly(2026, 11, 18), ["Laptop 14\"", "Laptop sleeve"], 72_500m, "Delayed",   "Ekart",     "EK99812"),
    ];

    private readonly ConcurrentDictionary<string, SupportTicket> _tickets = new();
    private int _ticketSeq = 5000;

    public Customer? FindCustomer(string email) =>
        _customers.FirstOrDefault(c => c.Email.Equals(email.Trim(), StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<Order> OrdersFor(string email) =>
        _orders.Where(o => o.CustomerEmail.Equals(email.Trim(), StringComparison.OrdinalIgnoreCase))
               .OrderByDescending(o => o.OrderedOn).ToList();

    public Order? FindOrder(string orderId) =>
        _orders.FirstOrDefault(o => o.OrderId.Equals(orderId.Trim(), StringComparison.OrdinalIgnoreCase));

    public SupportTicket CreateTicket(string email, string category, string priority, string summary)
    {
        var id = $"TKT-{Interlocked.Increment(ref _ticketSeq)}";
        var ticket = new SupportTicket(id, email, category, priority, summary, DateTimeOffset.UtcNow);
        _tickets[id] = ticket;
        return ticket;
    }
}
