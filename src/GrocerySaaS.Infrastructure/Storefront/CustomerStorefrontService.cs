using System.Data;
using GrocerySaaS.Application.Storefront;
using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Delivery;
using GrocerySaaS.Domain.Inventory;
using GrocerySaaS.Domain.Orders;
using GrocerySaaS.Domain.Products;
using GrocerySaaS.Domain.Tenants;
using GrocerySaaS.Domain.Users;
using GrocerySaaS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GrocerySaaS.Infrastructure.Storefront;

/// <summary>Public catalog plus customer-owned cart, address book and COD checkout operations.</summary>
public sealed class CustomerStorefrontService(IDbContextFactory<GroceryDbContext> contextFactory,
    ITenantContext tenantContext, UserManager<User> userManager)
{
    private readonly Dictionary<Guid, int> _guestCart = [];
    private Guid TenantId => tenantContext.TenantId
        ?? throw new InvalidOperationException("A resolved store tenant is required.");

    public async Task<StorefrontBrand> GetBrandAsync(CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(t => t.Id == TenantId, ct)
            ?? throw new KeyNotFoundException("Store was not found.");
        return new StorefrontBrand(tenant.Name, tenant.Subdomain, tenant.PrimaryColor, tenant.SecondaryColor,
            tenant.Currency, tenant.LogoPath, tenant.ContactPhone);
    }

    public async Task<IReadOnlyList<StoreCategory>> GetCategoriesAsync(CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        return await db.Categories.AsNoTracking().Where(c => c.IsActive && c.ParentCategoryId == null)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new StoreCategory(c.Id, c.Name, c.ImagePath,
                db.Products.Count(p => p.CategoryId == c.Id)))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<StoreCategory>> GetCatalogCategoriesAsync(CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        return await db.Categories.AsNoTracking().Where(c => c.IsActive)
            .OrderBy(c => c.ParentCategoryId).ThenBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new StoreCategory(c.Id, c.Name, c.ImagePath,
                db.Products.Count(p => p.CategoryId == c.Id)))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<StoreProduct>> GetProductsAsync(string? search = null, Guid? categoryId = null,
        decimal? minPrice = null, decimal? maxPrice = null, string sort = "featured", CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var query = db.Products.AsNoTracking().Where(p => p.StockQuantity >= 0 &&
            (p.CategoryId == null || db.Categories.Any(c => c.Id == p.CategoryId && c.IsActive)));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(p => p.Name.ToLower().Contains(term) || p.Description.ToLower().Contains(term) || p.Sku.ToLower().Contains(term));
        }
        if (categoryId is Guid category) query = query.Where(p => p.CategoryId == category);
        if (minPrice is decimal min) query = query.Where(p => (p.DiscountPrice ?? p.Price) >= min);
        if (maxPrice is decimal max) query = query.Where(p => (p.DiscountPrice ?? p.Price) <= max);
        var products = await query.Select(p => new StoreProduct(p.Id, p.Name, p.Description, p.Sku, p.Price,
            p.DiscountPrice, p.Unit, p.StockQuantity,
            p.Images.OrderBy(i => i.SortOrder).Select(i => i.ImagePath).FirstOrDefault(),
            p.CategoryId, p.Category == null ? null : p.Category.Name, p.CreatedAtUtc)).ToListAsync(ct);
        return sort switch
        {
            "price-low" => products.OrderBy(p => p.CurrentPrice).ThenBy(p => p.Name).ToArray(),
            "price-high" => products.OrderByDescending(p => p.CurrentPrice).ThenBy(p => p.Name).ToArray(),
            "name" => products.OrderBy(p => p.Name).ToArray(),
            "newest" => products.OrderByDescending(p => p.CreatedAtUtc).ToArray(),
            _ => products.OrderByDescending(p => p.StockQuantity > 0).ThenBy(p => p.Name).ToArray()
        };
    }

    public async Task<StoreProduct?> GetProductAsync(Guid productId, CancellationToken ct = default) =>
        (await GetProductsAsync(ct: ct)).SingleOrDefault(p => p.Id == productId);

    public async Task<IReadOnlyList<DeliveryAreaChoice>> GetDeliveryAreasAsync(CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        return await db.DeliveryAreas.AsNoTracking().Where(a => a.IsActive)
            .OrderBy(a => a.SortOrder).ThenBy(a => a.Name)
            .Select(a => new DeliveryAreaChoice(a.Id, a.Name, a.DeliveryFee, a.MinimumOrderAmount)).ToListAsync(ct);
    }

    public async Task<ShoppingCart> GetCartAsync(Guid? customerId, CancellationToken ct = default)
    {
        if (customerId is Guid id)
        {
            await EnsureCustomerAsync(id);
            await using var db = await contextFactory.CreateDbContextAsync(ct);
            var cart = await db.CustomerCarts.AsNoTracking().Where(c => c.CustomerId == id)
                .SelectMany(c => c.Items).Select(i => new { i.ProductId, i.Quantity }).ToListAsync(ct);
            return await BuildCartViewAsync(cart.ToDictionary(x => x.ProductId, x => x.Quantity), ct);
        }
        return await BuildCartViewAsync(_guestCart, ct);
    }

    public async Task<ShoppingCart> AddToCartAsync(Guid? customerId, Guid productId, int quantity = 1,
        CancellationToken ct = default)
    {
        if (quantity is < 1 or > 99) throw new InvalidOperationException("Choose a quantity between 1 and 99.");
        var product = await FindAvailableProductAsync(productId, ct);
        if (product is null) throw new KeyNotFoundException("This item is no longer available.");
        if (customerId is Guid id)
        {
            await EnsureCustomerAsync(id);
            await using var db = await contextFactory.CreateDbContextAsync(ct);
            var cart = await db.CustomerCarts.Include(c => c.Items).SingleOrDefaultAsync(c => c.CustomerId == id, ct);
            if (cart is null)
            {
                cart = new CustomerCart { CustomerId = id };
                db.CustomerCarts.Add(cart);
            }
            var line = cart.Items.SingleOrDefault(i => i.ProductId == productId);
            var nextQuantity = (line?.Quantity ?? 0) + quantity;
            if (nextQuantity > product.StockQuantity) throw new InvalidOperationException($"Only {product.StockQuantity} {product.Unit} available.");
            if (line is null) cart.Items.Add(new CustomerCartItem { ProductId = productId, Quantity = quantity });
            else line.Quantity = nextQuantity;
            cart.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return await GetCartAsync(id, ct);
        }
        var guestQuantity = _guestCart.GetValueOrDefault(productId) + quantity;
        if (guestQuantity > product.StockQuantity) throw new InvalidOperationException($"Only {product.StockQuantity} {product.Unit} available.");
        _guestCart[productId] = guestQuantity;
        return await GetCartAsync(null, ct);
    }

    public async Task<ShoppingCart> SetCartQuantityAsync(Guid? customerId, Guid productId, int quantity,
        CancellationToken ct = default)
    {
        if (quantity <= 0) return await RemoveFromCartAsync(customerId, productId, ct);
        if (quantity > 99) throw new InvalidOperationException("A maximum of 99 of each item can be ordered.");
        var product = await FindAvailableProductAsync(productId, ct)
            ?? throw new KeyNotFoundException("This item is no longer available.");
        if (quantity > product.StockQuantity) throw new InvalidOperationException($"Only {product.StockQuantity} {product.Unit} available.");
        if (customerId is Guid id)
        {
            await EnsureCustomerAsync(id);
            await using var db = await contextFactory.CreateDbContextAsync(ct);
            var line = await db.CustomerCartItems.Include(i => i.Cart)
                .SingleOrDefaultAsync(i => i.Cart.CustomerId == id && i.ProductId == productId, ct)
                ?? throw new KeyNotFoundException("Cart item was not found.");
            line.Quantity = quantity;
            line.Cart.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        else _guestCart[productId] = quantity;
        return await GetCartAsync(customerId, ct);
    }

    public async Task<ShoppingCart> RemoveFromCartAsync(Guid? customerId, Guid productId, CancellationToken ct = default)
    {
        if (customerId is Guid id)
        {
            await EnsureCustomerAsync(id);
            await using var db = await contextFactory.CreateDbContextAsync(ct);
            var line = await db.CustomerCartItems.Include(i => i.Cart)
                .SingleOrDefaultAsync(i => i.Cart.CustomerId == id && i.ProductId == productId, ct);
            if (line is not null)
            {
                line.Cart.UpdatedAtUtc = DateTimeOffset.UtcNow;
                db.CustomerCartItems.Remove(line);
                await db.SaveChangesAsync(ct);
            }
        }
        else _guestCart.Remove(productId);
        return await GetCartAsync(customerId, ct);
    }

    public async Task<IReadOnlyList<CustomerAddressView>> GetAddressesAsync(Guid customerId, CancellationToken ct = default)
    {
        await EnsureCustomerAsync(customerId);
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var addresses = await db.CustomerAddresses.AsNoTracking().Where(a => a.CustomerId == customerId)
            .Select(a => new { Address = new CustomerAddressView(a.Id, a.Label, a.RecipientName, a.PhoneNumber,
                a.AddressLine1, a.AddressLine2, a.City, a.Region, a.PostalCode, a.Country,
                a.DeliveryAreaId, a.DeliveryArea.Name, a.DeliveryArea.DeliveryFee,
                a.DeliveryArea.MinimumOrderAmount, a.IsDefault), a.CreatedAtUtc }).ToListAsync(ct);
        return addresses.OrderByDescending(a => a.Address.IsDefault).ThenByDescending(a => a.CreatedAtUtc)
            .Select(a => a.Address).ToArray();
    }

    public async Task<CustomerAddressView> SaveAddressAsync(Guid customerId, AddressDraft draft, CancellationToken ct = default)
    {
        await EnsureCustomerAsync(customerId);
        ValidateAddress(draft);
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var area = await db.DeliveryAreas.SingleOrDefaultAsync(a => a.Id == draft.DeliveryAreaId && a.IsActive, ct)
            ?? throw new InvalidOperationException("Choose an active delivery area for this store.");
        var address = draft.Id is Guid addressId
            ? await db.CustomerAddresses.SingleOrDefaultAsync(a => a.Id == addressId && a.CustomerId == customerId, ct)
                ?? throw new KeyNotFoundException("Address was not found.")
            : new CustomerAddress { CustomerId = customerId };
        if (draft.IsDefault || !await db.CustomerAddresses.AnyAsync(a => a.CustomerId == customerId, ct))
        {
            await db.CustomerAddresses.Where(a => a.CustomerId == customerId && a.IsDefault)
                .ExecuteUpdateAsync(setters => setters.SetProperty(a => a.IsDefault, false), ct);
            address.IsDefault = true;
        }
        else address.IsDefault = false;
        address.Label = draft.Label.Trim();
        address.RecipientName = draft.RecipientName.Trim();
        address.PhoneNumber = draft.PhoneNumber.Trim();
        address.AddressLine1 = draft.AddressLine1.Trim();
        address.AddressLine2 = Clean(draft.AddressLine2);
        address.City = draft.City.Trim();
        address.Region = Clean(draft.Region);
        address.PostalCode = Clean(draft.PostalCode);
        address.Country = draft.Country.Trim();
        address.DeliveryAreaId = area.Id;
        if (draft.Id is null) db.CustomerAddresses.Add(address);
        await db.SaveChangesAsync(ct);
        return (await GetAddressesAsync(customerId, ct)).Single(a => a.Id == address.Id);
    }

    public async Task DeleteAddressAsync(Guid customerId, Guid addressId, CancellationToken ct = default)
    {
        await EnsureCustomerAsync(customerId);
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var address = await db.CustomerAddresses.SingleOrDefaultAsync(a => a.Id == addressId && a.CustomerId == customerId, ct)
            ?? throw new KeyNotFoundException("Address was not found.");
        db.CustomerAddresses.Remove(address);
        if (address.IsDefault)
        {
            var next = await db.CustomerAddresses.Where(a => a.CustomerId == customerId && a.Id != addressId)
                .OrderByDescending(a => a.CreatedAtUtc).FirstOrDefaultAsync(ct);
            if (next is not null) next.IsDefault = true;
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<OrderReceipt> PlaceCashOnDeliveryOrderAsync(Guid customerId, Guid addressId,
        CancellationToken ct = default)
    {
        var customer = await EnsureCustomerAsync(customerId);
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var cart = await db.CustomerCarts.Include(c => c.Items).SingleOrDefaultAsync(c => c.CustomerId == customerId, ct)
            ?? throw new InvalidOperationException("Your cart is empty.");
        if (cart.Items.Count == 0) throw new InvalidOperationException("Your cart is empty.");
        var address = await db.CustomerAddresses.Include(a => a.DeliveryArea)
            .SingleOrDefaultAsync(a => a.Id == addressId && a.CustomerId == customerId, ct)
            ?? throw new KeyNotFoundException("Choose a saved delivery address.");
        if (!address.DeliveryArea.IsActive) throw new InvalidOperationException("This delivery area is no longer available.");
        var ids = cart.Items.Select(i => i.ProductId).ToArray();
        var products = await db.Products.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        if (products.Count != ids.Length) throw new InvalidOperationException("One or more cart items are no longer available.");
        foreach (var item in cart.Items)
        {
            var product = products[item.ProductId];
            if (product.StockQuantity < item.Quantity)
                throw new InvalidOperationException($"Only {product.StockQuantity} {product.Unit} of {product.Name} are available. Update your cart and try again.");
        }
        var subtotal = cart.Items.Sum(i => (products[i.ProductId].DiscountPrice ?? products[i.ProductId].Price) * i.Quantity);
        if (subtotal < address.DeliveryArea.MinimumOrderAmount)
            throw new InvalidOperationException($"The minimum order for {address.DeliveryArea.Name} is {address.DeliveryArea.MinimumOrderAmount:0.00}.");
        var order = new CustomerOrder
        {
            CustomerId = customerId,
            DeliveryAreaId = address.DeliveryAreaId,
            OrderNumber = $"MP-{DateTimeOffset.UtcNow:yyMMdd}-{Guid.NewGuid():N}"[..20].ToUpperInvariant(),
            Status = CustomerOrderStatuses.Pending,
            PaymentMethod = "CashOnDelivery",
            ItemCount = cart.Items.Sum(i => i.Quantity),
            Subtotal = subtotal,
            DeliveryFee = address.DeliveryArea.DeliveryFee,
            Total = subtotal + address.DeliveryArea.DeliveryFee,
            RecipientName = address.RecipientName,
            PhoneNumber = address.PhoneNumber,
            AddressLine1 = address.AddressLine1,
            AddressLine2 = address.AddressLine2,
            City = address.City,
            Region = address.Region,
            PostalCode = address.PostalCode,
            Country = address.Country,
            DeliveryAreaName = address.DeliveryArea.Name
        };
        foreach (var item in cart.Items)
        {
            var product = products[item.ProductId];
            var unitPrice = product.DiscountPrice ?? product.Price;
            order.Items.Add(new CustomerOrderItem
            {
                ProductId = product.Id, ProductName = product.Name, Unit = product.Unit,
                UnitPrice = unitPrice, Quantity = item.Quantity, LineTotal = unitPrice * item.Quantity
            });
        }
        var currency = await db.Tenants.AsNoTracking().Where(t => t.Id == TenantId).Select(t => t.Currency).SingleAsync(ct);
        order.Payments.Add(new PaymentRecord
        {
            Provider = "CashOnDelivery", Status = PaymentStatuses.Pending, Amount = order.Total,
            Currency = currency.ToUpperInvariant()
        });
        order.StatusHistory.Add(new CustomerOrderStatusHistory
        {
            EventType = "StatusChanged", Status = order.Status, ActorRole = RoleNames.Customer,
            ActorUserId = customer.Id, ActorName = customer.DisplayName,
            Note = "Order placed; awaiting store confirmation."
        });
        db.CustomerOrders.Add(order);
        db.CustomerCarts.Remove(cart); // Clearing the full basket leaves no stale parent row behind.
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await GetOrderReceiptAsync(customerId, order.Id, ct)
            ?? throw new InvalidOperationException("Order placed, but its confirmation could not be loaded.");
    }

    public async Task<OrderReceipt?> GetOrderReceiptAsync(Guid customerId, Guid orderId, CancellationToken ct = default)
    {
        await EnsureCustomerAsync(customerId);
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        return await db.CustomerOrders.AsNoTracking().Where(o => o.Id == orderId && o.CustomerId == customerId)
            .Select(o => new OrderReceipt(o.Id, o.OrderNumber, o.Status, o.PaymentMethod, o.ItemCount,
                o.Subtotal, o.DeliveryFee, o.Total, o.CreatedAtUtc, o.RecipientName, o.PhoneNumber,
                o.AddressLine1, o.AddressLine2, o.City, o.Region, o.PostalCode, o.Country,
                o.DeliveryAreaName, o.Items.OrderBy(i => i.ProductName)
                    .Select(i => new OrderLineView(i.ProductName, i.Unit, i.UnitPrice, i.Quantity, i.LineTotal)).ToArray(),
                o.DiscountAmount, o.CouponCode, o.PaymentStatus))
            .SingleOrDefaultAsync(ct);
    }

    public async Task<CustomerOrderTracking?> GetOrderTrackingAsync(Guid customerId, Guid orderId,
        CancellationToken ct = default)
    {
        await EnsureCustomerAsync(customerId);
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var order = await db.CustomerOrders.AsNoTracking().Include(o => o.Items).Include(o => o.StatusHistory)
            .SingleOrDefaultAsync(o => o.Id == orderId && o.CustomerId == customerId, ct);
        if (order is null) return null;
        var receipt = new OrderReceipt(order.Id, order.OrderNumber, order.Status, order.PaymentMethod,
            order.ItemCount, order.Subtotal, order.DeliveryFee, order.Total, order.CreatedAtUtc,
            order.RecipientName, order.PhoneNumber, order.AddressLine1, order.AddressLine2, order.City,
            order.Region, order.PostalCode, order.Country, order.DeliveryAreaName,
            order.Items.OrderBy(i => i.ProductName).Select(i => new OrderLineView(i.ProductName, i.Unit,
                i.UnitPrice, i.Quantity, i.LineTotal)).ToArray(), order.DiscountAmount, order.CouponCode, order.PaymentStatus);
        var timeline = order.StatusHistory.OrderBy(h => h.CreatedAtUtc).ThenBy(h => h.Id)
            .Select(h => new CustomerOrderHistoryEntry(h.Status, h.EventType, h.ActorName, h.Note, h.CreatedAtUtc)).ToArray();
        return new CustomerOrderTracking(receipt, timeline);
    }

    private async Task<ShoppingCart> BuildCartViewAsync(IReadOnlyDictionary<Guid, int> quantities, CancellationToken ct)
    {
        if (quantities.Count == 0) return ShoppingCart.Empty;
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var ids = quantities.Keys.ToArray();
        var products = await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id))
            .Select(p => new StoreProduct(p.Id, p.Name, p.Description, p.Sku, p.Price, p.DiscountPrice,
                p.Unit, p.StockQuantity, p.Images.OrderBy(i => i.SortOrder).Select(i => i.ImagePath).FirstOrDefault(),
                p.CategoryId, p.Category == null ? null : p.Category.Name, p.CreatedAtUtc)).ToListAsync(ct);
        var lines = products.Select(p => new CartLine(p.Id, p.Name, p.ImagePath, p.Unit,
            p.CurrentPrice, quantities[p.Id], p.StockQuantity)).ToArray();
        return new ShoppingCart(lines, lines.Sum(l => l.LineTotal), lines.Sum(l => l.Quantity));
    }

    private async Task<StoreProduct?> FindAvailableProductAsync(Guid id, CancellationToken ct)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        return await db.Products.AsNoTracking().Where(p => p.Id == id && p.StockQuantity > 0)
            .Select(p => new StoreProduct(p.Id, p.Name, p.Description, p.Sku, p.Price, p.DiscountPrice,
                p.Unit, p.StockQuantity, p.Images.OrderBy(i => i.SortOrder).Select(i => i.ImagePath).FirstOrDefault(),
                p.CategoryId, p.Category == null ? null : p.Category.Name, p.CreatedAtUtc)).SingleOrDefaultAsync(ct);
    }

    private async Task<User> EnsureCustomerAsync(Guid customerId)
    {
        var user = await userManager.FindByIdAsync(customerId.ToString());
        if (user is null || user.TenantId != TenantId || user.IsDeleted || !user.IsActive ||
            !await userManager.IsInRoleAsync(user, RoleNames.Customer))
            throw new UnauthorizedAccessException("A signed-in customer account for this store is required.");
        return user;
    }

    private static void ValidateAddress(AddressDraft draft)
    {
        if (draft.Label.Trim().Length is < 2 or > 40 || draft.RecipientName.Trim().Length is < 2 or > 160 ||
            draft.PhoneNumber.Trim().Length is < 7 or > 40 || draft.AddressLine1.Trim().Length is < 5 or > 200 ||
            draft.City.Trim().Length is < 2 or > 100 || draft.Country.Trim().Length is < 2 or > 100)
            throw new InvalidOperationException("Complete the required address fields with valid details.");
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
