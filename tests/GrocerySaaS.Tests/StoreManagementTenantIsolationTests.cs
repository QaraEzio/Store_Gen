using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Delivery;
using GrocerySaaS.Domain.Plans;
using GrocerySaaS.Domain.Orders;
using GrocerySaaS.Domain.Tenants;
using GrocerySaaS.Domain.Users;
using GrocerySaaS.Infrastructure.Persistence;
using GrocerySaaS.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace GrocerySaaS.Tests;

public sealed class StoreManagementTenantIsolationTests
{
    [Fact]
    public async Task Delivery_areas_and_orders_are_invisible_after_switching_store_tenant()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var context = new TenantContext { TenantId = tenantA, Subdomain = "store-a" };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<ITenantContext>(_ => context);
        services.AddDbContext<GroceryDbContext>(o => o.UseSqlite(connection));
        services.AddIdentityCore<User>().AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<GroceryDbContext>();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GroceryDbContext>();
        await db.Database.EnsureCreatedAsync();
        var planA = new Plan { Name = "A", MaxProducts = 10 };
        var planB = new Plan { Name = "B", MaxProducts = 10 };
        db.Plans.AddRange(planA, planB);
        db.Tenants.AddRange(
            new Tenant { Id = tenantA, Name = "Store A", Subdomain = "store-a", PlanId = planA.Id },
            new Tenant { Id = tenantB, Name = "Store B", Subdomain = "store-b", PlanId = planB.Id });
        await db.SaveChangesAsync();
        var areaA = new DeliveryArea { Name = "A zone", DeliveryFee = 1m, MinimumOrderAmount = 5m };
        db.DeliveryAreas.Add(areaA);
        await db.SaveChangesAsync();
        var idA = areaA.Id;
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var customer = new User { UserName = "isolation@example.test", Email = "isolation@example.test", DisplayName = "Isolation Customer" };
        Assert.True((await userManager.CreateAsync(customer)).Succeeded);
        var customerId = customer.Id;
        db.CustomerOrders.Add(new CustomerOrder
        {
            CustomerId = customerId, DeliveryAreaId = idA, OrderNumber = "A-ORDER-1", Status = "Delivered",
            ItemCount = 1, Subtotal = 10m, DeliveryFee = 1m, Total = 11m
        });
        await db.SaveChangesAsync();

        context.TenantId = tenantB;
        context.Subdomain = "store-b";
        Assert.Empty(await db.DeliveryAreas.ToListAsync());
        Assert.Empty(await db.CustomerOrders.ToListAsync());
        var areaB = new DeliveryArea { Name = "B zone", DeliveryFee = 2m, MinimumOrderAmount = 8m };
        db.DeliveryAreas.Add(areaB);
        await db.SaveChangesAsync();
        var idB = areaB.Id;
        Assert.Equal(tenantB, areaB.TenantId);

        context.TenantId = tenantA;
        context.Subdomain = "store-a";
        Assert.Equal("A zone", (await db.DeliveryAreas.SingleAsync()).Name);
        Assert.Null(await db.DeliveryAreas.SingleOrDefaultAsync(a => a.Id == idB));
        Assert.Equal(customerId, (await db.CustomerOrders.SingleAsync()).CustomerId);

        context.TenantId = tenantB;
        Assert.Equal("B zone", (await db.DeliveryAreas.SingleAsync()).Name);
        Assert.Null(await db.DeliveryAreas.SingleOrDefaultAsync(a => a.Id == idA));
    }
}
