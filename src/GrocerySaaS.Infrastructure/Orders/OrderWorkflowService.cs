using System.Data;
using GrocerySaaS.Application.Orders;
using GrocerySaaS.Application.Payments;
using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Inventory;
using GrocerySaaS.Domain.Orders;
using GrocerySaaS.Domain.Users;
using GrocerySaaS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GrocerySaaS.Infrastructure.Orders;

/// <summary>Tenant-aware order lifecycle. Confirmation/cancellation and stock movement commit atomically.</summary>
public sealed class OrderWorkflowService(IDbContextFactory<GroceryDbContext> contextFactory,
    ITenantContext tenantContext, UserManager<User> userManager, IOrderEmailService? orderEmailService = null)
{
    private Guid TenantId => tenantContext.TenantId
        ?? throw new InvalidOperationException("A resolved store tenant is required.");

    public async Task<IReadOnlyList<OrderAdminRow>> GetAdminOrdersAsync(string? status = null,
        string? search = null, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var query = db.CustomerOrders.AsNoTracking().Include(o => o.Customer).Include(o => o.DeliveryMan).AsQueryable();
        if (!string.IsNullOrWhiteSpace(status) && CustomerOrderStatuses.All.Contains(status))
            query = query.Where(o => o.Status == status);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(o => o.OrderNumber.ToLower().Contains(term) ||
                o.Customer.DisplayName.ToLower().Contains(term) || (o.Customer.Email ?? "").ToLower().Contains(term));
        }
        var rows = await query.Select(o => new OrderAdminRow(o.Id, o.OrderNumber, o.Customer.DisplayName,
            o.Customer.Email ?? "", o.Status, o.ItemCount, o.Total, o.DeliveryAreaName,
            o.DeliveryMan == null ? null : o.DeliveryMan.DisplayName, o.CreatedAtUtc)).ToListAsync(ct);
        return rows.OrderByDescending(o => o.CreatedAtUtc).ToArray();
    }

    public async Task<OrderAdminDetail?> GetAdminOrderAsync(Guid orderId, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var order = await db.CustomerOrders.AsNoTracking()
            .Include(o => o.Customer).Include(o => o.DeliveryMan)
            .Include(o => o.Items).Include(o => o.StatusHistory).Include(o => o.Payments)
            .SingleOrDefaultAsync(o => o.Id == orderId, ct);
        return order is null ? null : MapAdminDetail(order);
    }

    public async Task<IReadOnlyList<OrderDeliveryManOption>> GetActiveDeliveryMenAsync(CancellationToken ct = default)
    {
        var drivers = await userManager.GetUsersInRoleAsync(RoleNames.DeliveryMan);
        return drivers.Where(d => d.IsActive && !d.IsDeleted && d.TenantId == TenantId)
            .OrderBy(d => d.DisplayName)
            .Select(d => new OrderDeliveryManOption(d.Id, d.DisplayName, d.PhoneNumber ?? "")).ToArray();
    }

    public async Task<OrderAdminDetail> AssignDeliveryManAsync(Guid orderId, Guid? deliveryManId,
        Guid actorId, string? note = null, CancellationToken ct = default)
    {
        var actor = await EnsureActorAsync(actorId, RoleNames.ShopAdmin);
        User? driver = null;
        if (deliveryManId is Guid id) driver = await EnsureActorAsync(id, RoleNames.DeliveryMan);
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var order = await db.CustomerOrders.Include(o => o.StatusHistory).SingleOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new KeyNotFoundException("Order was not found in this store.");
        if (order.Status is CustomerOrderStatuses.Delivered or CustomerOrderStatuses.Cancelled)
            throw new InvalidOperationException("A completed or cancelled order cannot be assigned.");
        if (order.Status == CustomerOrderStatuses.PickedUp && driver?.Id != order.DeliveryManId)
            throw new InvalidOperationException("A picked-up order cannot be reassigned.");
        if (order.DeliveryManId == driver?.Id) return (await GetAdminOrderAsync(orderId, ct))!;
        order.DeliveryManId = driver?.Id;
        Touch(order);
        db.CustomerOrderStatusHistory.Add(NewHistory(order, "DeliveryAssigned", actor,
            driver is null ? "Delivery assignment removed." : $"Assigned to {driver.DisplayName}.", RoleNames.ShopAdmin));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await GetAdminOrderAsync(orderId, ct))!;
    }

    public async Task<OrderAdminDetail> ChangeAdminStatusAsync(Guid orderId, string nextStatus,
        Guid actorId, string? note = null, CancellationToken ct = default)
    {
        if (!CustomerOrderStatuses.All.Contains(nextStatus))
            throw new InvalidOperationException("Choose a valid order status.");
        var actor = await EnsureActorAsync(actorId, RoleNames.ShopAdmin);
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var order = await db.CustomerOrders.Include(o => o.Items).Include(o => o.StatusHistory)
            .SingleOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new KeyNotFoundException("Order was not found in this store.");
        if (!CanAdminTransition(order.Status, nextStatus))
            throw new InvalidOperationException($"An order cannot move from {CustomerOrderStatuses.Display(order.Status)} to {CustomerOrderStatuses.Display(nextStatus)}.");
        if (nextStatus == CustomerOrderStatuses.ReadyForPickup && order.DeliveryManId is null)
            throw new InvalidOperationException("Assign an active delivery person before marking this order ready for pickup.");

        if (nextStatus == CustomerOrderStatuses.Confirmed) await CommitInventoryAsync(db, order, ct);
        if (nextStatus == CustomerOrderStatuses.Cancelled) await RestoreInventoryAsync(db, order, ct);
        order.Status = nextStatus;
        order.FailureReason = null;
        Touch(order);
        db.CustomerOrderStatusHistory.Add(NewHistory(order, "StatusChanged", actor,
            Clean(note) ?? $"Order status changed to {CustomerOrderStatuses.Display(nextStatus)}.", RoleNames.ShopAdmin));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (orderEmailService is not null) await orderEmailService.SendStatusUpdateBestEffortAsync(orderId, ct);
        return (await GetAdminOrderAsync(orderId, ct))!;
    }

    public async Task<IReadOnlyList<DriverOrderRow>> GetAssignedOrdersAsync(Guid deliveryManId,
        bool activeOnly = true, CancellationToken ct = default)
    {
        await EnsureActorAsync(deliveryManId, RoleNames.DeliveryMan);
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var query = db.CustomerOrders.AsNoTracking().Where(o => o.DeliveryManId == deliveryManId);
        if (activeOnly) query = query.Where(o => o.Status != CustomerOrderStatuses.Delivered && o.Status != CustomerOrderStatuses.Cancelled);
        var orders = await query.Select(o => new DriverOrderRow(o.Id, o.OrderNumber, o.Status,
            o.RecipientName, o.PhoneNumber, o.AddressLine1, o.AddressLine2, o.City, o.Region,
            o.PostalCode, o.Country, o.DeliveryAreaName, o.ItemCount, o.Total, o.CreatedAtUtc, o.FailureReason)).ToListAsync(ct);
        return orders.OrderBy(o => DriverPriority(o.Status)).ThenBy(o => o.CreatedAtUtc).ToArray();
    }

    public async Task<DriverOrderDetail?> GetAssignedOrderAsync(Guid deliveryManId, Guid orderId,
        CancellationToken ct = default)
    {
        await EnsureActorAsync(deliveryManId, RoleNames.DeliveryMan);
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var order = await db.CustomerOrders.AsNoTracking().Include(o => o.Items).Include(o => o.StatusHistory)
            .SingleOrDefaultAsync(o => o.Id == orderId && o.DeliveryManId == deliveryManId, ct);
        return order is null ? null : new DriverOrderDetail(MapDriverRow(order),
            order.Items.OrderBy(i => i.ProductName).Select(MapItem).ToArray(), MapTimeline(order.StatusHistory));
    }

    public async Task<DriverOrderDetail> ChangeDriverStatusAsync(Guid deliveryManId, Guid orderId,
        string nextStatus, string? failureReason, CancellationToken ct = default)
    {
        var driver = await EnsureActorAsync(deliveryManId, RoleNames.DeliveryMan);
        if (nextStatus is not (CustomerOrderStatuses.PickedUp or CustomerOrderStatuses.Delivered or CustomerOrderStatuses.Failed))
            throw new InvalidOperationException("Choose Picked Up, Delivered, or Failed.");
        if (nextStatus == CustomerOrderStatuses.Failed && (failureReason?.Trim().Length ?? 0) is < 5 or > 500)
            throw new InvalidOperationException("Add a delivery failure reason between 5 and 500 characters.");
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var order = await db.CustomerOrders.Include(o => o.Items).Include(o => o.StatusHistory)
            .SingleOrDefaultAsync(o => o.Id == orderId && o.DeliveryManId == deliveryManId, ct)
            ?? throw new KeyNotFoundException("This order is not assigned to your account.");
        var valid = (order.Status == CustomerOrderStatuses.ReadyForPickup && nextStatus == CustomerOrderStatuses.PickedUp) ||
                    (order.Status == CustomerOrderStatuses.PickedUp && nextStatus is CustomerOrderStatuses.Delivered or CustomerOrderStatuses.Failed);
        if (!valid) throw new InvalidOperationException($"You cannot move this order from {CustomerOrderStatuses.Display(order.Status)} to {CustomerOrderStatuses.Display(nextStatus)}.");
        order.Status = nextStatus;
        order.FailureReason = nextStatus == CustomerOrderStatuses.Failed ? failureReason!.Trim() : null;
        Touch(order);
        var note = nextStatus == CustomerOrderStatuses.Failed
            ? $"Delivery failed: {order.FailureReason}" : $"Delivery marked {CustomerOrderStatuses.Display(nextStatus).ToLowerInvariant()}.";
        db.CustomerOrderStatusHistory.Add(NewHistory(order, "StatusChanged", driver, note, RoleNames.DeliveryMan));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (orderEmailService is not null) await orderEmailService.SendStatusUpdateBestEffortAsync(orderId, ct);
        return (await GetAssignedOrderAsync(deliveryManId, orderId, ct))!;
    }

    public async Task<IReadOnlyList<OrderTimelineEntry>> GetCustomerTimelineAsync(Guid customerId,
        Guid orderId, CancellationToken ct = default)
    {
        await EnsureActorAsync(customerId, RoleNames.Customer);
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var order = await db.CustomerOrders.AsNoTracking().Include(o => o.StatusHistory)
            .SingleOrDefaultAsync(o => o.Id == orderId && o.CustomerId == customerId, ct)
            ?? throw new KeyNotFoundException("Order was not found for this customer.");
        return MapTimeline(order.StatusHistory);
    }

    private async Task CommitInventoryAsync(GroceryDbContext db, CustomerOrder order, CancellationToken ct)
    {
        if (order.InventoryCommitted) throw new InvalidOperationException("Inventory was already committed for this order.");
        var ids = order.Items.Select(i => i.ProductId).Distinct().ToArray();
        var products = await db.Products.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        foreach (var item in order.Items)
        {
            if (!products.TryGetValue(item.ProductId, out var product))
                throw new InvalidOperationException($"{item.ProductName} is no longer available. This order cannot be confirmed.");
            if (product.StockQuantity < item.Quantity)
                throw new InvalidOperationException($"Not enough stock for {item.ProductName}. Available: {product.StockQuantity}, ordered: {item.Quantity}.");
        }
        foreach (var item in order.Items)
        {
            var product = products[item.ProductId];
            var before = product.StockQuantity;
            product.StockQuantity -= item.Quantity;
            db.InventoryMovements.Add(new InventoryMovement
            {
                ProductId = product.Id, Type = InventoryMovementType.Sale,
                QuantityBefore = before, QuantityChange = -item.Quantity, QuantityAfter = product.StockQuantity,
                CreatedByUserId = order.CustomerId, Note = $"Order confirmed: {order.OrderNumber}"
            });
        }
        order.InventoryCommitted = true;
        order.InventoryRestored = false;
    }

    private async Task RestoreInventoryAsync(GroceryDbContext db, CustomerOrder order, CancellationToken ct)
    {
        if (!order.InventoryCommitted || order.InventoryRestored) return;
        var ids = order.Items.Select(i => i.ProductId).Distinct().ToArray();
        var products = await db.Products.IgnoreQueryFilters().Where(p => p.TenantId == TenantId && ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);
        foreach (var item in order.Items)
        {
            if (!products.TryGetValue(item.ProductId, out var product))
                throw new InvalidOperationException($"Cannot restore stock for missing product {item.ProductName}; contact support before cancelling.");
        }
        foreach (var item in order.Items)
        {
            var product = products[item.ProductId];
            var before = product.StockQuantity;
            product.StockQuantity += item.Quantity;
            db.InventoryMovements.Add(new InventoryMovement
            {
                ProductId = product.Id, Type = InventoryMovementType.OrderCancellation,
                QuantityBefore = before, QuantityChange = item.Quantity, QuantityAfter = product.StockQuantity,
                CreatedByUserId = order.CustomerId, Note = $"Cancelled order: {order.OrderNumber}"
            });
        }
        order.InventoryRestored = true;
    }

    private async Task<User> EnsureActorAsync(Guid id, string role)
    {
        var user = await userManager.FindByIdAsync(id.ToString());
        if (user is null || user.TenantId != TenantId || user.IsDeleted || !user.IsActive ||
            !await userManager.IsInRoleAsync(user, role))
            throw new UnauthorizedAccessException("An active account with permission for this store is required.");
        return user;
    }

    private static bool CanAdminTransition(string current, string next) => current switch
    {
        CustomerOrderStatuses.Pending => next is CustomerOrderStatuses.Confirmed or CustomerOrderStatuses.Cancelled,
        CustomerOrderStatuses.Confirmed => next is CustomerOrderStatuses.Preparing or CustomerOrderStatuses.Cancelled,
        CustomerOrderStatuses.Preparing => next is CustomerOrderStatuses.ReadyForPickup or CustomerOrderStatuses.Cancelled,
        CustomerOrderStatuses.ReadyForPickup => next == CustomerOrderStatuses.Cancelled,
        CustomerOrderStatuses.Failed => next is CustomerOrderStatuses.Preparing or CustomerOrderStatuses.ReadyForPickup or CustomerOrderStatuses.Cancelled,
        _ => false
    };

    private static void Touch(CustomerOrder order)
    {
        order.UpdatedAtUtc = DateTimeOffset.UtcNow;
        order.ConcurrencyStamp = Guid.NewGuid().ToString("N");
    }

    private static CustomerOrderStatusHistory NewHistory(CustomerOrder order, string eventType,
        User actor, string? note, string actorRole) => new()
    {
        Order = order, OrderId = order.Id, EventType = eventType, Status = order.Status,
        ActorRole = actorRole, ActorUserId = actor.Id, ActorName = actor.DisplayName,
        Note = note
    };

    private static OrderAdminDetail MapAdminDetail(CustomerOrder order) => new(
        order.Id, order.OrderNumber, order.Status, order.PaymentMethod, order.PaymentStatus,
        order.DiscountAmount, order.CouponCode, order.Payments.OrderBy(p => p.CreatedAtUtc)
            .Select(p => new PaymentAttemptView(p.Provider, p.Status, p.Amount, p.Currency, p.ProviderReference, p.CreatedAtUtc)).ToArray(),
        order.ItemCount, order.Subtotal, order.DeliveryFee, order.Total, order.CreatedAtUtc,
        order.Customer.DisplayName, order.Customer.Email ?? "", order.Customer.PhoneNumber,
        order.RecipientName, order.PhoneNumber, order.AddressLine1, order.AddressLine2,
        order.City, order.Region, order.PostalCode, order.Country, order.DeliveryAreaName,
        order.DeliveryManId, order.DeliveryMan?.DisplayName, order.DeliveryMan?.PhoneNumber,
        order.FailureReason, order.Items.OrderBy(i => i.ProductName).Select(MapItem).ToArray(), MapTimeline(order.StatusHistory));

    private static DriverOrderRow MapDriverRow(CustomerOrder o) => new(o.Id, o.OrderNumber, o.Status,
        o.RecipientName, o.PhoneNumber, o.AddressLine1, o.AddressLine2, o.City, o.Region,
        o.PostalCode, o.Country, o.DeliveryAreaName, o.ItemCount, o.Total, o.CreatedAtUtc, o.FailureReason);
    private static OrderLineDetail MapItem(CustomerOrderItem i) =>
        new(i.ProductName, i.Unit, i.UnitPrice, i.Quantity, i.LineTotal);
    private static OrderTimelineEntry[] MapTimeline(IEnumerable<CustomerOrderStatusHistory> events) => events
        .OrderBy(e => e.CreatedAtUtc).ThenBy(e => e.Id)
        .Select(e => new OrderTimelineEntry(e.Id, e.EventType, e.Status,
            e.EventType switch { "DeliveryAssigned" => "Delivery assignment", "PaymentSucceeded" => "Payment received", "PaymentFailed" => "Payment issue", "PaymentRetry" => "Payment retry", _ => CustomerOrderStatuses.Display(e.Status) }, 
            e.ActorRole, e.ActorName, e.Note, e.CreatedAtUtc)).ToArray();
    private static int DriverPriority(string status) => status switch
    {
        CustomerOrderStatuses.ReadyForPickup => 0, CustomerOrderStatuses.PickedUp => 1,
        CustomerOrderStatuses.Failed => 2, _ => 3
    };
    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
