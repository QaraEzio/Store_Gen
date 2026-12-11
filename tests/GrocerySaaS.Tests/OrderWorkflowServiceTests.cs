using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Application.Orders;
using GrocerySaaS.Domain.Delivery;
using GrocerySaaS.Domain.Inventory;
using GrocerySaaS.Domain.Orders;
using GrocerySaaS.Domain.Plans;
using GrocerySaaS.Domain.Products;
using GrocerySaaS.Domain.Tenants;
using GrocerySaaS.Domain.Users;
using GrocerySaaS.Infrastructure.Orders;
using GrocerySaaS.Infrastructure.Persistence;
using GrocerySaaS.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace GrocerySaaS.Tests;

public sealed class OrderWorkflowServiceTests
{
    [Fact]
    public async Task Admin_confirmation_commits_stock_cancel_restores_it_and_history_is_persistent()
    {
        await using var dbConnection = new SqliteConnection("Data Source=:memory:");
        await dbConnection.OpenAsync();
        var tenantId = Guid.NewGuid();
        var tenant = new TenantContext { TenantId = tenantId, Subdomain = "orchard" };
        var services = CreateServices(dbConnection, tenant);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GroceryDbContext>();
        await db.Database.EnsureCreatedAsync();
        await SeedStoreAsync(db, tenantId, "orchard");
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var customer = await AddUserAsync(users, roles, tenantId, "customer@orchard.test", "Jamie", RoleNames.Customer);
        var admin = await AddUserAsync(users, roles, tenantId, "admin@orchard.test", "Store Admin", RoleNames.ShopAdmin);
        var driver = await AddUserAsync(users, roles, tenantId, "driver@orchard.test", "Robin Driver", RoleNames.DeliveryMan);
        var product = new Product { TenantId = tenantId, Name = "Peaches", Description = "Ripe", Sku = "PEACH-1", Unit = "box", Price = 10m, StockQuantity = 8 };
        db.Products.Add(product);
        var order = new CustomerOrder
        {
            TenantId = tenantId, CustomerId = customer.Id, OrderNumber = "MP-TEST-100", Status = CustomerOrderStatuses.Pending,
            ItemCount = 3, Subtotal = 30m, DeliveryFee = 3m, Total = 33m,
            RecipientName = "Jamie", PhoneNumber = "555-0100", AddressLine1 = "10 Orchard Way", City = "Los Angeles",
            Country = "United States", DeliveryAreaName = "Central",
            Items = [new CustomerOrderItem { TenantId = tenantId, ProductId = product.Id, ProductName = "Peaches", Unit = "box", UnitPrice = 10m, Quantity = 3, LineTotal = 30m }]
        };
        order.StatusHistory.Add(new CustomerOrderStatusHistory { TenantId = tenantId, Status = order.Status, ActorRole = RoleNames.Customer, ActorName = "Jamie", Note = "Order placed" });
        db.CustomerOrders.Add(order);
        await db.SaveChangesAsync();

        var service = scope.ServiceProvider.GetRequiredService<OrderWorkflowService>();
        product.StockQuantity = 2;
        await db.SaveChangesAsync();
        var notEnoughStock = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ChangeAdminStatusAsync(order.Id, CustomerOrderStatuses.Confirmed, admin.Id));
        Assert.Contains("Not enough stock", notEnoughStock.Message);
        Assert.Equal(2, await db.Products.IgnoreQueryFilters().Where(p => p.Id == product.Id).Select(p => p.StockQuantity).SingleAsync());
        Assert.Empty(await db.InventoryMovements.IgnoreQueryFilters().ToListAsync());
        product.StockQuantity = 8;
        await db.SaveChangesAsync();
        var confirmed = await service.ChangeAdminStatusAsync(order.Id, CustomerOrderStatuses.Confirmed, admin.Id);
        Assert.Equal(CustomerOrderStatuses.Confirmed, confirmed.Status);
        Assert.True(await db.Products.IgnoreQueryFilters().Where(p => p.Id == product.Id).Select(p => p.StockQuantity).SingleAsync() == 5);
        Assert.Equal(1, await db.InventoryMovements.IgnoreQueryFilters().CountAsync(m => m.ProductId == product.Id));
        var insufficient = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ChangeAdminStatusAsync(order.Id, CustomerOrderStatuses.Confirmed, admin.Id));
        Assert.Contains("cannot move", insufficient.Message);

        var assigned = await service.AssignDeliveryManAsync(order.Id, driver.Id, admin.Id);
        Assert.Equal(driver.Id, assigned.DeliveryManId);
        await service.ChangeAdminStatusAsync(order.Id, CustomerOrderStatuses.Preparing, admin.Id);
        await service.ChangeAdminStatusAsync(order.Id, CustomerOrderStatuses.ReadyForPickup, admin.Id);
        await service.ChangeDriverStatusAsync(driver.Id, order.Id, CustomerOrderStatuses.PickedUp, null);
        await service.ChangeDriverStatusAsync(driver.Id, order.Id, CustomerOrderStatuses.Failed, "Customer unavailable at address");
        var driverDetail = await service.GetAssignedOrderAsync(driver.Id, order.Id);
        Assert.Equal(CustomerOrderStatuses.Failed, driverDetail!.Order.Status);
        Assert.Equal("Customer unavailable at address", driverDetail.Order.FailureReason);
        Assert.Contains(driverDetail.Timeline, e => e.Status == CustomerOrderStatuses.Failed && e.Note!.Contains("Customer unavailable"));

        await service.ChangeAdminStatusAsync(order.Id, CustomerOrderStatuses.Cancelled, admin.Id, "Cancelled after failed delivery");
        Assert.Equal(8, await db.Products.IgnoreQueryFilters().Where(p => p.Id == product.Id).Select(p => p.StockQuantity).SingleAsync());
        Assert.Equal(1, await db.InventoryMovements.IgnoreQueryFilters().CountAsync(m => m.ProductId == product.Id && m.Type == InventoryMovementType.OrderCancellation));
        Assert.Equal(8, await db.CustomerOrderStatusHistory.IgnoreQueryFilters().CountAsync(h => h.OrderId == order.Id));
        Assert.Equal(8, (await service.GetAdminOrderAsync(order.Id))!.Timeline.Count);
    }

    [Fact]
    public async Task Assigned_delivery_access_is_limited_to_own_orders_and_failure_requires_reason()
    {
        await using var dbConnection = new SqliteConnection("Data Source=:memory:");
        await dbConnection.OpenAsync();
        var tenantId = Guid.NewGuid();
        var context = new TenantContext { TenantId = tenantId, Subdomain = "market" };
        var services = CreateServices(dbConnection, context);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GroceryDbContext>();
        await db.Database.EnsureCreatedAsync();
        await SeedStoreAsync(db, tenantId, "market");
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var customer = await AddUserAsync(users, roles, tenantId, "c@market.test", "Customer", RoleNames.Customer);
        var admin = await AddUserAsync(users, roles, tenantId, "a@market.test", "Admin", RoleNames.ShopAdmin);
        var assignedDriver = await AddUserAsync(users, roles, tenantId, "d@market.test", "Assigned Driver", RoleNames.DeliveryMan);
        var otherDriver = await AddUserAsync(users, roles, tenantId, "other@market.test", "Other Driver", RoleNames.DeliveryMan);
        var first = new CustomerOrder { TenantId = tenantId, CustomerId = customer.Id, DeliveryManId = assignedDriver.Id, OrderNumber = "ORDER-OWN", Status = CustomerOrderStatuses.ReadyForPickup, RecipientName = "Customer", PhoneNumber = "555", AddressLine1 = "1 Main", City = "LA", Country = "US", DeliveryAreaName = "Central" };
        var second = new CustomerOrder { TenantId = tenantId, CustomerId = customer.Id, DeliveryManId = otherDriver.Id, OrderNumber = "ORDER-OTHER", Status = CustomerOrderStatuses.ReadyForPickup, RecipientName = "Customer", PhoneNumber = "555", AddressLine1 = "2 Main", City = "LA", Country = "US", DeliveryAreaName = "Central" };
        db.CustomerOrders.AddRange(first, second);
        await db.SaveChangesAsync();
        var service = scope.ServiceProvider.GetRequiredService<OrderWorkflowService>();
        var own = Assert.Single(await service.GetAssignedOrdersAsync(assignedDriver.Id));
        Assert.Equal("ORDER-OWN", own.OrderNumber);
        Assert.Null(await service.GetAssignedOrderAsync(assignedDriver.Id, second.Id));
        var denied = await Assert.ThrowsAsync<KeyNotFoundException>(() => service.ChangeDriverStatusAsync(assignedDriver.Id, second.Id, CustomerOrderStatuses.PickedUp, null));
        Assert.Contains("not assigned", denied.Message);
        var noReason = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ChangeDriverStatusAsync(assignedDriver.Id, first.Id, CustomerOrderStatuses.Failed, "  "));
        Assert.Contains("failure reason", noReason.Message);
        await service.ChangeDriverStatusAsync(assignedDriver.Id, first.Id, CustomerOrderStatuses.PickedUp, null);
        var failed = await service.ChangeDriverStatusAsync(assignedDriver.Id, first.Id, CustomerOrderStatuses.Failed, "Gate code did not work");
        Assert.Equal("Gate code did not work", failed.Order.FailureReason);

        context.TenantId = Guid.NewGuid();
        context.Subdomain = "other-store";
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetAssignedOrdersAsync(assignedDriver.Id));
    }

    private static ServiceCollection CreateServices(SqliteConnection connection, TenantContext tenant)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<ITenantContext>(_ => tenant);
        services.AddDbContext<GroceryDbContext>(o => o.UseSqlite(connection));
        services.AddScoped<IDbContextFactory<GroceryDbContext>, TenantDbContextFactory>();
        services.AddIdentityCore<User>(options => options.User.RequireUniqueEmail = true)
            .AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<GroceryDbContext>();
        services.AddScoped<OrderWorkflowService>();
        return services;
    }

    private static async Task SeedStoreAsync(GroceryDbContext db, Guid tenantId, string subdomain)
    {
        var plan = new Plan { Name = "Test", MaxProducts = 50, MaxDeliveryMen = 10 };
        db.Plans.Add(plan);
        db.Tenants.Add(new Tenant { Id = tenantId, Name = subdomain, Subdomain = subdomain, PlanId = plan.Id });
        db.DeliveryAreas.Add(new DeliveryArea { TenantId = tenantId, Name = "Central", DeliveryFee = 3, MinimumOrderAmount = 0 });
        await db.SaveChangesAsync();
    }

    private static async Task<User> AddUserAsync(UserManager<User> manager, RoleManager<IdentityRole<Guid>> roleManager,
        Guid tenantId, string email, string name, string role)
    {
        if (!await roleManager.RoleExistsAsync(role))
            Assert.True((await roleManager.CreateAsync(new IdentityRole<Guid>(role))).Succeeded);
        var user = new User { TenantId = tenantId, UserName = email, Email = email, DisplayName = name, EmailConfirmed = true, IsActive = true };
        Assert.True((await manager.CreateAsync(user, "StrongPassword!2026")).Succeeded);
        Assert.True((await manager.AddToRoleAsync(user, role)).Succeeded);
        return user;
    }
}
