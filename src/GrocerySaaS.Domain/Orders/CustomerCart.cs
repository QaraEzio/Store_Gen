using GrocerySaaS.Domain.Common;

namespace GrocerySaaS.Domain.Orders;

public sealed class CustomerCart : ITenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid CustomerId { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public ICollection<CustomerCartItem> Items { get; set; } = new List<CustomerCartItem>();
}

public sealed class CustomerCartItem : ITenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid CartId { get; set; }
    public CustomerCart Cart { get; set; } = null!;
    public Guid ProductId { get; set; }
    public int Quantity { get; set; }
}
