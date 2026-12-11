using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Application.Management;
using GrocerySaaS.Domain.Plans;
using GrocerySaaS.Domain.Tenants;
using GrocerySaaS.Domain.Users;
using GrocerySaaS.Domain.Orders;
using GrocerySaaS.Infrastructure.Management;
using GrocerySaaS.Infrastructure.Persistence;
using GrocerySaaS.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace GrocerySaaS.Tests;

public sealed class StoreManagementServiceTests
{
    [Fact]
    public async Task Delivery_profiles_obey_plan_seats_and_area_assignment_with_secure_passwords()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var tenantId = Guid.NewGuid();
        var context = new TenantContext { TenantId = tenantId, Subdomain = "garden" };
        var planId = Guid.NewGuid();
        var services = CreateServices(connection, context);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GroceryDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.Plans.Add(new Plan { Id = planId, Name = "One driver", MaxProducts = 20, MaxDeliveryMen = 1 });
        db.Tenants.Add(new Tenant { Id = tenantId, Name = "Garden", Subdomain = "garden", PlanId = planId });
        await db.SaveChangesAsync();
        await SeedRoleAsync(scope.ServiceProvider, RoleNames.DeliveryMan);

        var service = scope.ServiceProvider.GetRequiredService<StoreManagementService>();
        var area = await service.SaveDeliveryAreaAsync(new DeliveryAreaDraft
        {
            Name = "Central", DeliveryFee = 3.5m, MinimumOrderAmount = 20m, SortOrder = 1
        });
        var first = await service.CreateDeliveryManAsync(new DeliveryManDraft
        {
            DisplayName = "Aye Chan", Email = "aye@example.test", PhoneNumber = "+1 555 0110", DeliveryAreaId = area.Id,
            Password = "StrongDelivery!2026"
        });
        Assert.Equal("Central", first.DeliveryAreaName);
        Assert.True(first.IsActive);
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var createdAccount = await userManager.FindByIdAsync(first.Id.ToString());
        Assert.NotNull(createdAccount);
        Assert.NotNull(createdAccount.PasswordHash); // Identity stores only its password hash.

        var full = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateDeliveryManAsync(
            new DeliveryManDraft { DisplayName = "Bo Min", Email = "bo@example.test", Password = "StrongDelivery!2026" }));
        Assert.Contains("plan allows up to 1", full.Message);
        await service.SetDeliveryManActiveAsync(first.Id, false);
        var second = await service.CreateDeliveryManAsync(new DeliveryManDraft
        {
            DisplayName = "Bo Min", Email = "bo@example.test", Password = "StrongDelivery!2026"
        });
        Assert.Equal("Bo Min", second.DisplayName);
        var cannotReactivate = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SetDeliveryManActiveAsync(first.Id, true));
        Assert.Contains("plan allows up to 1", cannotReactivate.Message);
        var edited = await service.UpdateDeliveryManAsync(second.Id, new DeliveryManDraft
        {
            DisplayName = "Bo Min Aung", Email = "bo@example.test", PhoneNumber = "+1 555 0111", DeliveryAreaId = area.Id
        });
        Assert.Equal("Bo Min Aung", edited.DisplayName);
        Assert.Equal("+1 555 0111", edited.PhoneNumber);
    }

    [Fact]
    public async Task Customer_history_aggregates_orders_and_block_unblock_changes_active_status()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var tenantId = Guid.NewGuid();
        var context = new TenantContext { TenantId = tenantId, Subdomain = "market" };
        var planId = Guid.NewGuid();
        var services = CreateServices(connection, context);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GroceryDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.Plans.Add(new Plan { Id = planId, Name = "Basic", MaxProducts = 20, MaxDeliveryMen = 2 });
        db.Tenants.Add(new Tenant { Id = tenantId, Name = "Market", Subdomain = "market", PlanId = planId });
        await db.SaveChangesAsync();
        await SeedRoleAsync(scope.ServiceProvider, RoleNames.Customer);
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var customer = new User { UserName = "customer@example.test", Email = "customer@example.test", DisplayName = "Customer One", EmailConfirmed = true };
        Assert.True((await userManager.CreateAsync(customer)).Succeeded);
        Assert.True((await userManager.AddToRoleAsync(customer, RoleNames.Customer)).Succeeded);
        var area = new GrocerySaaS.Domain.Delivery.DeliveryArea { Name = "Riverside", DeliveryFee = 4m, MinimumOrderAmount = 10m };
        db.DeliveryAreas.Add(area);
        await db.SaveChangesAsync();
        db.CustomerOrders.Add(new CustomerOrder
        {
            CustomerId = customer.Id, DeliveryAreaId = area.Id, OrderNumber = "ORD-1001", Status = "Delivered",
            ItemCount = 3, Subtotal = 24m, DeliveryFee = 4m, Total = 28m,
            CreatedAtUtc = DateTimeOffset.UtcNow.AddDays(-2)
        });
        await db.SaveChangesAsync();

        var service = scope.ServiceProvider.GetRequiredService<StoreManagementService>();
        var row = Assert.Single(await service.GetCustomersAsync("customer@example.test"));
        Assert.Equal(1, row.OrderCount);
        Assert.Equal(28m, row.LifetimeValue);
        var history = Assert.Single(await service.GetCustomerOrderHistoryAsync(customer.Id));
        Assert.Equal("ORD-1001", history.OrderNumber);
        Assert.Equal("Riverside", history.DeliveryAreaName);

        var blocked = await service.SetCustomerBlockedAsync(customer.Id, blocked: true);
        Assert.False(blocked.IsActive);
        var unblocked = await service.SetCustomerBlockedAsync(customer.Id, blocked: false);
        Assert.True(unblocked.IsActive);
    }

    private static ServiceCollection CreateServices(SqliteConnection connection, TenantContext context)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<ITenantContext>(_ => context);
        services.AddDbContext<GroceryDbContext>(options => options.UseSqlite(connection));
        services.AddScoped<IDbContextFactory<GroceryDbContext>, TenantDbContextFactory>();
        services.AddIdentityCore<User>(options => options.User.RequireUniqueEmail = true)
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<GroceryDbContext>();
        services.AddScoped<StoreManagementService>();
        return services;
    }

    private static async Task SeedRoleAsync(IServiceProvider services, string roleName)
    {
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        Assert.True((await roleManager.CreateAsync(new IdentityRole<Guid>(roleName))).Succeeded);
    }
}
