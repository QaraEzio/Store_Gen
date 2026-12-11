using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Catalog;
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

public sealed class CustomerCatalogQueryTests
{
    [Fact]
    public async Task Search_category_price_filter_and_price_sort_operate_on_store_catalog()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var tenantId = Guid.NewGuid();
        var otherTenantId = Guid.NewGuid();
        var tenantContext = new TenantContext { TenantId = tenantId, Subdomain = "catalog" };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<ITenantContext>(_ => tenantContext);
        services.AddDbContext<GroceryDbContext>(o => o.UseSqlite(connection));
        services.AddScoped<IDbContextFactory<GroceryDbContext>, TenantDbContextFactory>();
        services.AddIdentityCore<User>().AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<GroceryDbContext>();
        services.AddScoped<CustomerStorefrontService>();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GroceryDbContext>();
        await db.Database.EnsureCreatedAsync();
        var plan = new Plan { Name = "Catalog", MaxProducts = 10 };
        db.Plans.Add(plan);
        db.Tenants.AddRange(
            new Tenant { Id = tenantId, Name = "Catalog", Subdomain = "catalog", PlanId = plan.Id },
            new Tenant { Id = otherTenantId, Name = "Other", Subdomain = "other", PlanId = plan.Id });
        var produce = new Category { Name = "Produce", SortOrder = 1 };
        var bakery = new Category { Name = "Bakery", SortOrder = 2 };
        db.Categories.AddRange(produce, bakery);
        db.Products.AddRange(
            new Product { Name = "Gala apple", Description = "Crisp fruit", Sku = "APL-1", Price = 3m, Unit = "each", StockQuantity = 12, Category = produce },
            new Product { Name = "Apple cider", Description = "Pressed apples", Sku = "DRK-1", Price = 8m, Unit = "bottle", StockQuantity = 4, Category = produce },
            new Product { Name = "Sourdough loaf", Description = "Slow fermented", Sku = "BAK-1", Price = 6m, Unit = "loaf", StockQuantity = 5, Category = bakery });
        await db.SaveChangesAsync();

        var store = scope.ServiceProvider.GetRequiredService<CustomerStorefrontService>();
        var search = await store.GetProductsAsync(search: "APPLE");
        Assert.Equal(2, search.Count);
        var filter = await store.GetProductsAsync(categoryId: produce.Id, minPrice: 3m, maxPrice: 6m);
        Assert.Equal("Gala apple", Assert.Single(filter).Name);
        var sorted = await store.GetProductsAsync(sort: "price-high");
        Assert.Equal("Apple cider", sorted[0].Name);
        Assert.Equal("Gala apple", sorted[^1].Name);

        tenantContext.TenantId = otherTenantId;
        tenantContext.Subdomain = "other";
        Assert.Empty(await store.GetProductsAsync());
        Assert.Empty(await store.GetCategoriesAsync());
    }
}
