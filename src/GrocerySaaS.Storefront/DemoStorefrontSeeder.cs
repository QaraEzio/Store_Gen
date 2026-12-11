using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Catalog;
using GrocerySaaS.Domain.Delivery;
using GrocerySaaS.Domain.Plans;
using GrocerySaaS.Domain.Products;
using GrocerySaaS.Domain.Tenants;
using GrocerySaaS.Domain.Users;
using GrocerySaaS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GrocerySaaS.Storefront;

/// <summary>Local-only sample data for designers/developers. Never runs outside Development + DemoMode.</summary>
public static class DemoStorefrontSeeder
{
    public static async Task InitializeAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GroceryDbContext>();
        await db.Database.EnsureCreatedAsync();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var roleName in RoleNames.All)
            if (!await roles.RoleExistsAsync(roleName))
                await roles.CreateAsync(new IdentityRole<Guid>(roleName));

        var tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(t => t.Subdomain == "freshmarket");
        if (tenant is not null) return;
        var plan = new Plan { Name = "Demo Market", MaxProducts = 100, MaxDeliveryMen = 8, MonthlyPrice = 0m };
        db.Plans.Add(plan);
        tenant = new Tenant
        {
            Id = Guid.Parse("41a77d22-cb0a-4d11-a883-9b1541b1b1c5"),
            Name = "Good Neighbor Market", Subdomain = "freshmarket", PlanId = plan.Id,
            PrimaryColor = "#245c45", SecondaryColor = "#e5b86a", Currency = "USD",
            ContactPhone = "+1 323 555 0147"
        };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        tenantContext.TenantId = tenant.Id;
        tenantContext.Subdomain = tenant.Subdomain;

        var produce = new Category { Name = "Produce", Description = "Seasonal fruit and vegetables.", SortOrder = 1 };
        var bakery = new Category { Name = "Bakery", Description = "Small-batch breads and baked treats.", SortOrder = 2 };
        var dairy = new Category { Name = "Dairy & eggs", Description = "Good things from nearby farms.", SortOrder = 3 };
        var pantry = new Category { Name = "Pantry", Description = "The everyday essentials, done well.", SortOrder = 4 };
        var drinks = new Category { Name = "Drinks", Description = "A little something to sip.", SortOrder = 5 };
        db.Categories.AddRange(produce, bakery, dairy, pantry, drinks);
        db.DeliveryAreas.Add(new DeliveryArea { Name = "Silver Lake & nearby", Description = "Local delivery zone.", DeliveryFee = 3.5m, MinimumOrderAmount = 20m, SortOrder = 1 });
        db.Products.AddRange(
            P("Heirloom tomatoes", "Sweet, sun-warmed tomatoes from the Saturday harvest.", "PRD-001", 5.50m, "basket", 28, produce),
            P("Cara Cara oranges", "Bright, rosy citrus with a naturally sweet finish.", "PRD-002", 4.25m, "bag", 32, produce),
            P("Wildflower sourdough", "Slow-fermented, crackly crust and a soft, tangy center.", "BAK-001", 8.00m, "loaf", 12, bakery),
            P("Olive focaccia", "Hand-dimpled with rosemary and a generous olive-oil gloss.", "BAK-002", 6.75m, "slab", 8, bakery),
            P("Pasture-raised eggs", "A dozen golden-yolk eggs from happy hens.", "DAR-001", 7.50m, "dozen", 18, dairy),
            P("Cultured butter", "Sweet cream butter, cultured slowly for extra character.", "DAR-002", 6.00m, "8 oz", 14, dairy),
            P("Wildflower honey", "Raw, local honey with notes of citrus blossom.", "PAN-001", 12.00m, "jar", 9, pantry),
            P("House granola", "Toasty oats, maple, seeds, and a pinch of sea salt.", "PAN-002", 9.00m, "pouch", 11, pantry),
            P("Meyer lemon soda", "A bright little sparkle made with real California lemons.", "DRK-001", 3.50m, "bottle", 20, drinks),
            P("Cold brew concentrate", "Chocolatey, smooth coffee for slow mornings.", "DRK-002", 14.00m, "bottle", 7, drinks));
        await db.SaveChangesAsync();
    }

    private static Product P(string name, string description, string sku, decimal price, string unit, int stock, Category category) =>
        new() { Name = name, Description = description, Sku = sku, Price = price, Unit = unit, StockQuantity = stock, Category = category };
}
