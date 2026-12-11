using GrocerySaaS.Application.Storefront;
using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Delivery;
using GrocerySaaS.Domain.Orders;
using GrocerySaaS.Domain.Plans;
using GrocerySaaS.Domain.Products;
using GrocerySaaS.Domain.Tenants;
using GrocerySaaS.Domain.Users;
using GrocerySaaS.Infrastructure.Persistence;
using GrocerySaaS.Infrastructure.Storefront;
using GrocerySaaS.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace GrocerySaaS.Tests;

public sealed class CustomerStorefrontServiceTests
{
    [Fact]
    public async Task Customer_cart_persists_and_cod_checkout_snapshots_address_and_decrements_stock()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var tenantId = Guid.NewGuid();
        var context = new TenantContext { TenantId = tenantId, Subdomain = "fresh" };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<ITenantContext>(_ => context);
        services.AddDbContext<GroceryDbContext>(o => o.UseSqlite(connection));
        services.AddScoped<IDbContextFactory<GroceryDbContext>, TenantDbContextFactory>();
        services.AddIdentityCore<User>(o => o.User.RequireUniqueEmail = true)
            .AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<GroceryDbContext>();
        services.AddScoped<CustomerStorefrontService>();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GroceryDbContext>();
        await db.Database.EnsureCreatedAsync();
        var plan = new Plan { Name = "Starter", MaxProducts = 25, MaxDeliveryMen = 2 };
        db.Plans.Add(plan);
        db.Tenants.Add(new Tenant { Id = tenantId, Name = "Fresh Market", Subdomain = "fresh", PlanId = plan.Id });
        var area = new DeliveryArea { Name = "Northside", DeliveryFee = 2.5m, MinimumOrderAmount = 10m };
        db.DeliveryAreas.Add(area);
        var product = new Product { Name = "Heirloom tomatoes", Description = "Ripe and ready.", Sku = "TOM-01", Price = 6m, Unit = "basket", StockQuantity = 5 };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        Assert.True((await roleManager.CreateAsync(new IdentityRole<Guid>(RoleNames.Customer))).Succeeded);
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var customer = new User { UserName = "buyer@fresh.test", Email = "buyer@fresh.test", DisplayName = "Jamie Buyer" };
        Assert.True((await userManager.CreateAsync(customer)).Succeeded);
        Assert.True((await userManager.AddToRoleAsync(customer, RoleNames.Customer)).Succeeded);
        var customerId = customer.Id;
        var productId = product.Id;
        var areaId = area.Id;
        var service = scope.ServiceProvider.GetRequiredService<CustomerStorefrontService>();

        var cart = await service.AddToCartAsync(customerId, productId, 2);
        Assert.Equal(2, cart.ItemCount);
        Assert.Equal(12m, cart.Subtotal);
        var address = await service.SaveAddressAsync(customerId, new AddressDraft
        {
            Label = "Home", RecipientName = "Jamie Buyer", PhoneNumber = "+1 555 0110",
            AddressLine1 = "12 Market Lane", City = "Los Angeles", Region = "CA", PostalCode = "90001",
            Country = "United States", DeliveryAreaId = areaId, IsDefault = true
        });

        var receipt = await service.PlaceCashOnDeliveryOrderAsync(customerId, address.Id);
        Assert.Equal("CashOnDelivery", receipt.PaymentMethod);
        Assert.StartsWith("MP-", receipt.OrderNumber);
        Assert.Equal("Pending", receipt.Status);
        Assert.Equal(12m, receipt.Subtotal);
        Assert.Equal(2.5m, receipt.DeliveryFee);
        Assert.Equal(14.5m, receipt.Total);
        Assert.Equal("12 Market Lane", receipt.AddressLine1);
        Assert.Equal("Northside", receipt.DeliveryAreaName);
        Assert.Equal("Heirloom tomatoes", Assert.Single(receipt.Items).ProductName);
        Assert.Equal(0, (await service.GetCartAsync(customerId)).ItemCount);
        Assert.Equal(5, await db.Products.IgnoreQueryFilters().AsNoTracking().Where(p => p.Id == productId).Select(p => p.StockQuantity).SingleAsync());
        Assert.Empty(await db.InventoryMovements.IgnoreQueryFilters().ToListAsync());
        var otherCustomer = new User { UserName = "other@fresh.test", Email = "other@fresh.test", DisplayName = "Other Buyer" };
        Assert.True((await userManager.CreateAsync(otherCustomer)).Succeeded);
        Assert.True((await userManager.AddToRoleAsync(otherCustomer, RoleNames.Customer)).Succeeded);
        Assert.Null(await service.GetOrderReceiptAsync(otherCustomer.Id, receipt.Id));
        Assert.Null(await service.GetOrderTrackingAsync(otherCustomer.Id, receipt.Id));
        Assert.Single((await service.GetOrderTrackingAsync(customerId, receipt.Id))!.Timeline);

        // A fresh service scope can still read the customer's persisted basket/address/order rows.
        await service.AddToCartAsync(customerId, productId, 1);
        await using var secondScope = provider.CreateAsyncScope();
        var secondService = secondScope.ServiceProvider.GetRequiredService<CustomerStorefrontService>();
        Assert.Equal(1, (await secondService.GetCartAsync(customerId)).ItemCount);
        var otherTenantId = Guid.NewGuid();
        db.Tenants.Add(new Tenant { Id = otherTenantId, Name = "Other store", Subdomain = "other", PlanId = plan.Id });
        await db.SaveChangesAsync();
        context.TenantId = otherTenantId;
        context.Subdomain = "other";
        Assert.Empty(await secondService.GetProductsAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => secondService.GetOrderTrackingAsync(customerId, receipt.Id));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => secondService.GetCartAsync(customerId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => secondService.GetAddressesAsync(customerId));
    }

    [Fact]
    public async Task Checkout_rejects_minimum_and_out_of_stock_without_creating_an_order()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var tenantId = Guid.NewGuid();
        var context = new TenantContext { TenantId = tenantId, Subdomain = "local" };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<ITenantContext>(_ => context);
        services.AddDbContext<GroceryDbContext>(o => o.UseSqlite(connection));
        services.AddScoped<IDbContextFactory<GroceryDbContext>, TenantDbContextFactory>();
        services.AddIdentityCore<User>().AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<GroceryDbContext>();
        services.AddScoped<CustomerStorefrontService>();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GroceryDbContext>();
        await db.Database.EnsureCreatedAsync();
        var plan = new Plan { Name = "Local", MaxProducts = 5 };
        db.Plans.Add(plan);
        db.Tenants.Add(new Tenant { Id = tenantId, Name = "Local", Subdomain = "local", PlanId = plan.Id });
        var area = new DeliveryArea { Name = "West", DeliveryFee = 1m, MinimumOrderAmount = 30m };
        var product = new Product { Name = "Apples", Description = "Crisp", Sku = "APL", Price = 4m, Unit = "bag", StockQuantity = 1 };
        db.DeliveryAreas.Add(area); db.Products.Add(product); await db.SaveChangesAsync();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        await roles.CreateAsync(new IdentityRole<Guid>(RoleNames.Customer));
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var customer = new User { UserName = "min@local.test", Email = "min@local.test", DisplayName = "Min" };
        Assert.True((await users.CreateAsync(customer)).Succeeded);
        await users.AddToRoleAsync(customer, RoleNames.Customer);
        var service = scope.ServiceProvider.GetRequiredService<CustomerStorefrontService>();
        var address = await service.SaveAddressAsync(customer.Id, new AddressDraft
        {
            Label = "Home", RecipientName = "Min Buyer", PhoneNumber = "555-0100", AddressLine1 = "1 West Street",
            City = "Los Angeles", Country = "United States", DeliveryAreaId = area.Id
        });
        await service.AddToCartAsync(customer.Id, product.Id);
        var minimum = await Assert.ThrowsAsync<InvalidOperationException>(() => service.PlaceCashOnDeliveryOrderAsync(customer.Id, address.Id));
        Assert.Contains("minimum order", minimum.Message);
        area.MinimumOrderAmount = 0m;
        product.StockQuantity = 0;
        await db.SaveChangesAsync();
        var outOfStock = await Assert.ThrowsAsync<InvalidOperationException>(() => service.PlaceCashOnDeliveryOrderAsync(customer.Id, address.Id));
        Assert.Contains("Only 0 bag", outOfStock.Message);
        Assert.Empty(await db.CustomerOrders.AsNoTracking().ToListAsync());
        Assert.Empty(await db.InventoryMovements.AsNoTracking().ToListAsync());
    }
}
