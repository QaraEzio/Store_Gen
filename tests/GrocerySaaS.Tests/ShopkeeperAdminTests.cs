using System.Security.Claims;
using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Catalog;
using GrocerySaaS.Domain.Inventory;
using GrocerySaaS.Domain.Plans;
using GrocerySaaS.Domain.Products;
using GrocerySaaS.Domain.Tenants;
using GrocerySaaS.Infrastructure.Persistence;
using GrocerySaaS.Infrastructure.Security;
using GrocerySaaS.Infrastructure.Tenancy;
using GrocerySaaS.ShopAdmin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace GrocerySaaS.Tests;

public sealed class ShopkeeperAdminTests
{
    [Fact]
    public async Task Catalog_entities_are_filtered_by_tenant_and_cross_tenant_mutation_is_rejected()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var tenantContext = new TenantContext { TenantId = tenantA };
        var options = new DbContextOptionsBuilder<GroceryDbContext>().UseSqlite(connection).Options;
        await using (var db = new GroceryDbContext(options, tenantContext))
        {
            await db.Database.EnsureCreatedAsync();
            var plan = new Plan { Name = "One", MaxProducts = 10 };
            db.Plans.Add(plan);
            db.Tenants.AddRange(new Tenant { Id = tenantA, Name = "A", Subdomain = "a", PlanId = plan.Id },
                new Tenant { Id = tenantB, Name = "B", Subdomain = "b", PlanId = plan.Id });
            await db.SaveChangesAsync();
            var category = new Category { Name = "Produce" };
            db.Categories.Add(category);
            await db.SaveChangesAsync();
            var product = new Product { Name = "Apples", Sku = "APL", Price = 4, CategoryId = category.Id, StockQuantity = 2 };
            db.Products.Add(product);
            await db.SaveChangesAsync();
            db.ProductImages.Add(new ProductImage { ProductId = product.Id, ImagePath = "/uploads/a/apple.png" });
            db.InventoryMovements.Add(new InventoryMovement { ProductId = product.Id, Type = InventoryMovementType.Opening,
                QuantityBefore = 0, QuantityChange = 2, QuantityAfter = 2 });
            await db.SaveChangesAsync();
        }

        tenantContext.TenantId = tenantB;
        await using (var otherTenant = new GroceryDbContext(options, tenantContext))
        {
            Assert.Empty(await otherTenant.Categories.ToListAsync());
            Assert.Empty(await otherTenant.Products.ToListAsync());
            Assert.Empty(await otherTenant.ProductImages.ToListAsync());
            Assert.Empty(await otherTenant.InventoryMovements.ToListAsync());
            var forged = new Category { Id = await ReadCategoryIdAsync(options, tenantContext, tenantA), TenantId = tenantA, Name = "Tampered" };
            otherTenant.Attach(forged);
            otherTenant.Entry(forged).State = EntityState.Modified;
            await Assert.ThrowsAsync<InvalidOperationException>(() => otherTenant.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task Category_create_edit_and_delete_enforces_one_level_hierarchy_and_product_links()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var tenantId = Guid.NewGuid();
        var tenantContext = new TenantContext { TenantId = tenantId };
        var options = new DbContextOptionsBuilder<GroceryDbContext>().UseSqlite(connection).Options;
        var planId = Guid.NewGuid();
        await using (var db = new GroceryDbContext(options, tenantContext))
        {
            await db.Database.EnsureCreatedAsync();
            db.Plans.Add(new Plan { Id = planId, Name = "Starter", MaxProducts = 10 });
            db.Tenants.Add(new Tenant { Id = tenantId, Name = "Shop", Subdomain = "shop", PlanId = planId });
            await db.SaveChangesAsync();
        }
        var shop = NewShopService(options, tenantContext);
        var rootId = await shop.SaveCategoryAsync(new CategoryDraft { Name = "Produce", SortOrder = 2 }, null);
        var subId = await shop.SaveCategoryAsync(new CategoryDraft { Name = "Fruit", ParentCategoryId = rootId, SortOrder = 1 }, null);
        Assert.Equal("Produce", Assert.Single(await shop.GetCategoriesAsync(), c => c.Id == subId).ParentName);

        var tooDeep = await Assert.ThrowsAsync<InvalidOperationException>(() => shop.SaveCategoryAsync(
            new CategoryDraft { Name = "Citrus", ParentCategoryId = subId }, null));
        Assert.Contains("one level", tooDeep.Message);

        await shop.SaveProductAsync(new ProductDraft { Name = "Apples", Sku = "APL", Price = 2, CategoryId = subId }, []);
        var inUse = await Assert.ThrowsAsync<InvalidOperationException>(() => shop.DeleteCategoryAsync(subId));
        Assert.Contains("products", inUse.Message);
        await shop.DeleteProductAsync((await shop.GetProductsAsync()).Single().Id);
        await shop.DeleteCategoryAsync(subId);
        await shop.DeleteCategoryAsync(rootId);
        Assert.Empty(await shop.GetCategoriesAsync());
    }

    [Fact]
    public async Task Product_plan_limit_and_inventory_movements_are_enforced_and_audited()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var tenantId = Guid.NewGuid();
        var tenantContext = new TenantContext { TenantId = tenantId, Subdomain = "fresh" };
        var options = new DbContextOptionsBuilder<GroceryDbContext>().UseSqlite(connection).Options;
        var planId = Guid.NewGuid();
        await using (var db = new GroceryDbContext(options, tenantContext))
        {
            await db.Database.EnsureCreatedAsync();
            db.Plans.Add(new Plan { Id = planId, Name = "Starter", MaxProducts = 1, MaxDeliveryMen = 3 });
            db.Tenants.Add(new Tenant { Id = tenantId, Name = "Fresh Shop", Subdomain = "fresh", PlanId = planId });
            await db.SaveChangesAsync();
        }
        var shop = NewShopService(options, tenantContext);
        var firstId = await shop.SaveProductAsync(new ProductDraft { Name = "Milk", Sku = "MILK", Price = 3.50m,
            DiscountPrice = 3m, Unit = "each", InitialStock = 4, LowStockThreshold = 5 }, []);

        var limitError = await Assert.ThrowsAsync<InvalidOperationException>(() => shop.SaveProductAsync(
            new ProductDraft { Name = "Bread", Sku = "BREAD", Price = 2m }, []));
        Assert.Contains("plan allows up to 1", limitError.Message);

        await shop.RecordMovementAsync(firstId, InventoryMovementType.Restock, 6, "Supplier delivery");
        await shop.RecordMovementAsync(firstId, InventoryMovementType.Sale, -3, "Damaged/returned order");
        await shop.RecordMovementAsync(firstId, InventoryMovementType.Adjustment, -2, "Cycle count");
        var item = Assert.Single(await shop.GetProductsAsync());
        Assert.Equal(5, item.StockQuantity);
        Assert.Equal(4, (await shop.GetInventoryMovementsAsync()).Count); // Opening plus three movements.
        var wouldGoNegative = await Assert.ThrowsAsync<InvalidOperationException>(() => shop.RecordMovementAsync(
            firstId, InventoryMovementType.Adjustment, -6, "Invalid adjustment"));
        Assert.Contains("negative", wouldGoNegative.Message);
    }

    [Fact]
    public async Task Shop_admin_auth_ticket_must_match_the_resolved_tenant()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var tenantContext = new TenantContext { TenantId = tenantB };
        var requirement = new ShopTenantRequirement();
        var handler = new ShopTenantAuthorizationHandler(tenantContext);
        var user = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.Role, "ShopAdmin"), new Claim("tenant_id", tenantA.ToString("D")), new Claim("shop_active", "true")
        ], "test"));
        var wrongTenantContext = new AuthorizationHandlerContext([requirement], user, null);
        await handler.HandleAsync(wrongTenantContext);
        Assert.False(wrongTenantContext.HasSucceeded);

        var matchingUser = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.Role, "ShopAdmin"), new Claim("tenant_id", tenantB.ToString("D")), new Claim("shop_active", "true")
        ], "test"));
        var correctTenantContext = new AuthorizationHandlerContext([requirement], matchingUser, null);
        await handler.HandleAsync(correctTenantContext);
        Assert.True(correctTenantContext.HasSucceeded);
    }

    private static ShopAdminService NewShopService(DbContextOptions<GroceryDbContext> options, ITenantContext tenantContext)
    {
        var env = new TestWebHostEnvironment(Path.Combine(Path.GetTempPath(), "shop-admin-tests", Guid.NewGuid().ToString("N")));
        return new ShopAdminService(new TenantDbContextFactory(options, tenantContext), tenantContext, new StoreImageStorage(env));
    }

    private static async Task<Guid> ReadCategoryIdAsync(DbContextOptions<GroceryDbContext> options,
        ITenantContext tenantContext, Guid ownerTenantId)
    {
        var previous = tenantContext.TenantId;
        tenantContext.TenantId = ownerTenantId;
        try
        {
            await using var db = new GroceryDbContext(options, tenantContext);
            return await db.Categories.Select(c => c.Id).SingleAsync();
        }
        finally { tenantContext.TenantId = previous; }
    }

    private sealed class TestWebHostEnvironment(string root) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "GrocerySaaS.Tests";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = root;
        public string EnvironmentName { get; set; } = "Testing";
        public string WebRootPath { get; set; } = root;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
