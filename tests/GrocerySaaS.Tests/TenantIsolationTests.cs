using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Invitations;
using GrocerySaaS.Domain.Auditing;
using GrocerySaaS.Domain.Plans;
using GrocerySaaS.Domain.Products;
using GrocerySaaS.Domain.Tenants;
using GrocerySaaS.Domain.Users;
using GrocerySaaS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using GrocerySaaS.Infrastructure.Tenancy;
using GrocerySaaS.SuperAdmin.Services;
using Xunit;

namespace GrocerySaaS.Tests;

public sealed class TenantIsolationTests
{
    [Fact]
    public async Task Query_filter_only_returns_the_current_tenants_products()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var (tenantContext, options) = CreateContext(connection, tenantA);

        await using (var seed = new GroceryDbContext(options, tenantContext))
        {
            await seed.Database.EnsureCreatedAsync();
            var planId = Guid.NewGuid();
            seed.Plans.Add(TestPlan(planId));
            seed.Tenants.AddRange(
                new Tenant { Id = tenantA, Name = "Ramu Store", Subdomain = "ramu", PlanId = planId },
                new Tenant { Id = tenantB, Name = "Mina Store", Subdomain = "mina", PlanId = planId });
            await seed.SaveChangesAsync();
            seed.Products.Add(new Product { Name = "Rice A", Sku = "RICE", Price = 10 });
            await seed.SaveChangesAsync();
        }

        tenantContext.TenantId = tenantB;
        await using var otherTenant = new GroceryDbContext(options, tenantContext);
        Assert.Empty(await otherTenant.Products.ToListAsync());

        tenantContext.TenantId = tenantA;
        await using var owner = new GroceryDbContext(options, tenantContext);
        Assert.Equal("Rice A", Assert.Single(await owner.Products.ToListAsync()).Name);
    }

    [Fact]
    public async Task Save_assigns_tenant_id_and_rejects_create_without_tenant()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var tenantId = Guid.NewGuid();
        var (context, options) = CreateContext(connection, tenantId);
        await using (var db = new GroceryDbContext(options, context))
        {
            await db.Database.EnsureCreatedAsync();
            var planId = Guid.NewGuid();
            db.Plans.Add(TestPlan(planId));
            db.Tenants.Add(new Tenant { Id = tenantId, Name = "Shop", Subdomain = "shop", PlanId = planId });
            await db.SaveChangesAsync();
            var product = new Product { TenantId = Guid.NewGuid(), Name = "Apples", Sku = "APL", Price = 2 };
            db.Products.Add(product);
            await db.SaveChangesAsync();
            Assert.Equal(tenantId, product.TenantId);
        }

        context.TenantId = null;
        await using var noTenantDb = new GroceryDbContext(options, context);
        noTenantDb.Products.Add(new Product { Name = "Should fail", Sku = "FAIL", Price = 1 });
        await Assert.ThrowsAsync<InvalidOperationException>(() => noTenantDb.SaveChangesAsync());
    }

    [Fact]
    public async Task Detached_update_cannot_overwrite_another_tenants_row()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var (context, options) = CreateContext(connection, tenantA);
        var productId = Guid.NewGuid();
        await using (var ownerDb = new GroceryDbContext(options, context))
        {
            await ownerDb.Database.EnsureCreatedAsync();
            var planId = Guid.NewGuid();
            ownerDb.Plans.Add(TestPlan(planId));
            ownerDb.Tenants.AddRange(
                new Tenant { Id = tenantA, Name = "A", Subdomain = "a", PlanId = planId },
                new Tenant { Id = tenantB, Name = "B", Subdomain = "b", PlanId = planId });
            await ownerDb.SaveChangesAsync();
            ownerDb.Products.Add(new Product { Id = productId, Name = "Owner's item", Sku = "OWN", Price = 5 });
            await ownerDb.SaveChangesAsync();
        }

        context.TenantId = tenantB;
        await using var attackerDb = new GroceryDbContext(options, context);
        var forged = new Product { Id = productId, TenantId = tenantB, Name = "Overwritten", Sku = "OWN", Price = 0 };
        attackerDb.Attach(forged);
        attackerDb.Entry(forged).State = EntityState.Modified;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => attackerDb.SaveChangesAsync());
    }

    [Fact]
    public async Task Delete_is_soft_and_hidden_from_normal_queries()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var tenantId = Guid.NewGuid();
        var (context, options) = CreateContext(connection, tenantId);
        await using var db = new GroceryDbContext(options, context);
        await db.Database.EnsureCreatedAsync();
        var planId = Guid.NewGuid();
        db.Plans.Add(TestPlan(planId));
        db.Tenants.Add(new Tenant { Id = tenantId, Name = "Shop", Subdomain = "shop", PlanId = planId });
        await db.SaveChangesAsync();
        var product = new Product { Name = "Milk", Sku = "MLK", Price = 4 };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        db.Products.Remove(product);
        await db.SaveChangesAsync();

        Assert.Empty(await db.Products.ToListAsync());
        Assert.True(await db.Products.IgnoreQueryFilters().AnyAsync(p => p.Id == product.Id && p.IsDeleted));
    }

    [Fact]
    public async Task Identity_users_are_filtered_by_tenant_and_global_admin_is_platform_scoped()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var (context, options) = CreateContext(connection, null);
        var planId = Guid.NewGuid();
        await using (var platformDb = new GroceryDbContext(options, context))
        {
            await platformDb.Database.EnsureCreatedAsync();
            platformDb.Plans.Add(TestPlan(planId));
            platformDb.Tenants.AddRange(
                new Tenant { Id = tenantA, Name = "A", Subdomain = "a", PlanId = planId },
                new Tenant { Id = tenantB, Name = "B", Subdomain = "b", PlanId = planId });
            await platformDb.SaveChangesAsync();
        }

        context.TenantId = tenantA;
        await using (var tenantDb = new GroceryDbContext(options, context))
        {
            tenantDb.Users.Add(TestUser("owner@example.test"));
            await tenantDb.SaveChangesAsync();
        }
        context.TenantId = tenantB;
        await using (var tenantDb = new GroceryDbContext(options, context))
        {
            tenantDb.Users.Add(TestUser("owner@example.test"));
            await tenantDb.SaveChangesAsync();
            Assert.Equal("owner@example.test", Assert.Single(await tenantDb.Users.ToListAsync()).Email);
        }
        context.TenantId = tenantA;
        await using (var tenantDb = new GroceryDbContext(options, context))
        {
            var owner = Assert.Single(await tenantDb.Users.ToListAsync());
            Assert.Equal("owner@example.test", owner.Email);
            tenantDb.Users.Remove(owner);
            await tenantDb.SaveChangesAsync();
            Assert.Empty(await tenantDb.Users.ToListAsync());
            Assert.True(await tenantDb.Users.IgnoreQueryFilters().AnyAsync(u => u.Id == owner.Id && u.IsDeleted));
        }

        context.TenantId = null;
        await using var platformUsers = new GroceryDbContext(options, context);
        platformUsers.Users.Add(TestUser("root@example.test"));
        await platformUsers.SaveChangesAsync();
        Assert.Equal("root@example.test", Assert.Single(await platformUsers.Users.ToListAsync()).Email);
    }

    [Fact]
    public async Task Invitation_resend_rotates_random_token_and_cancel_invalidates_it()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var tenantId = Guid.NewGuid();
        var context = new TestTenantContext();
        var options = new DbContextOptionsBuilder<GroceryDbContext>().UseSqlite(connection).Options;
        var factory = new PortalDbContextFactory(options, context);
        var planId = Guid.NewGuid();
        await using (var db = new GroceryDbContext(options, context))
        {
            await db.Database.EnsureCreatedAsync();
            db.Plans.Add(TestPlan(planId));
            db.Tenants.Add(new Tenant { Id = tenantId, Name = "Invite Shop", Subdomain = "invite-shop", PlanId = planId });
            await db.SaveChangesAsync();
        }

        var sender = new RecordingEmailSender();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Portal:PublicBaseUrl"] = "https://admin.test.example"
        }).Build();
        var service = new InvitationAdminService(factory, context, sender, config);
        await service.SendOrResendAsync(tenantId, "owner@example.test");
        Assert.Single(sender.Messages);
        Assert.Contains("http://invite-shop.localhost:8082/auth/login", sender.Messages[0].Body);
        var firstToken = ReadToken(sender.Messages[0].Body);
        await using (var firstRead = factory.CreateDbContext())
        {
            var first = await firstRead.Invitations.IgnoreQueryFilters().SingleAsync();
            Assert.Equal(InvitationAdminService.HashToken(firstToken), first.TokenHash);
            Assert.NotEqual(firstToken, first.TokenHash);
            Assert.InRange(first.ExpiresAtUtc, DateTimeOffset.UtcNow.AddHours(47.9), DateTimeOffset.UtcNow.AddHours(48.1));
        }

        await service.SendOrResendAsync(tenantId, "owner@example.test");
        var secondToken = ReadToken(sender.Messages[1].Body);
        Assert.NotEqual(firstToken, secondToken);
        var invites = await service.GetForTenantAsync(tenantId);
        Assert.Equal("Pending", invites[0].Status);
        Assert.Equal("Cancelled", invites[1].Status);
        await service.CancelAsync(tenantId, invites[0].Id);
        Assert.Equal("Cancelled", (await service.GetForTenantAsync(tenantId))[0].Status);
        Assert.Null(context.TenantId);
    }

    [Fact]
    public async Task Invite_acceptance_creates_tenant_scoped_shopadmin_and_is_one_time()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddScoped<ITenantContext, TenantContext>();
        services.AddDbContext<GroceryDbContext>(options => options.UseSqlite(connection));
        services.AddIdentityCore<User>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 12;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = true;
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<GroceryDbContext>()
            .AddDefaultTokenProviders();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GroceryDbContext>();
        await db.Database.EnsureCreatedAsync();
        var tenantId = Guid.NewGuid();
        var planId = Guid.NewGuid();
        db.Plans.Add(TestPlan(planId));
        db.Tenants.Add(new Tenant { Id = tenantId, Name = "Accept Shop", Subdomain = "accept-shop", PlanId = planId });
        await db.SaveChangesAsync();

        var seedConfiguration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Seed:SuperAdmin:Email"] = "root@example.test",
            ["Seed:SuperAdmin:Password"] = "Strong-Seed-Pass-123!"
        }).Build();
        await DatabaseInitializer.SeedInitialDataAsync(provider, seedConfiguration);

        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<GroceryDbContext>>();
        var factory = new PortalDbContextFactory(options, tenantContext);
        var sender = new RecordingEmailSender();
        var mailConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Portal:PublicBaseUrl"] = "https://admin.test.example"
        }).Build();
        await new InvitationAdminService(factory, tenantContext, sender, mailConfig)
            .SendOrResendAsync(tenantId, "shopkeeper@example.test");
        var token = ReadToken(sender.Messages.Single().Body);

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var acceptance = new InviteAcceptanceService(db, tenantContext, userManager);
        await acceptance.AcceptAsync(token, "Shopkeeper-Strong-123!");
        Assert.Null(tenantContext.TenantId); // the scoped platform context is restored after acceptance.
        var shopUser = await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Email == "shopkeeper@example.test");
        Assert.Equal(tenantId, shopUser.TenantId);
        Assert.True(await userManager.IsInRoleAsync(shopUser, RoleNames.ShopAdmin));
        Assert.Equal(InvitationStatus.Accepted,
            await db.Invitations.IgnoreQueryFilters().Select(i => i.Status).SingleAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => acceptance.AcceptAsync(token, "Another-Strong-123!"));
    }

    [Fact]
    public async Task Bootstrap_seed_creates_default_plan_roles_and_hashed_superadmin()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddScoped<ITenantContext, TenantContext>();
        services.AddDbContext<GroceryDbContext>(options => options.UseSqlite(connection));
        services.AddIdentityCore<User>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 12;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = true;
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<GroceryDbContext>()
            .AddDefaultTokenProviders();
        await using var provider = services.BuildServiceProvider();
        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GroceryDbContext>();
            await db.Database.EnsureCreatedAsync();
        }

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Seed:SuperAdmin:Email"] = "root@example.test",
            ["Seed:SuperAdmin:Password"] = "Strong-Seed-Pass-123!",
            ["Seed:SuperAdmin:DisplayName"] = "Test Owner"
        }).Build();
        await DatabaseInitializer.SeedInitialDataAsync(provider, config);

        await using var resultScope = provider.CreateAsyncScope();
        var userManager = resultScope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var roleManager = resultScope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var superAdmin = await userManager.FindByEmailAsync("root@example.test");
        Assert.NotNull(superAdmin);
        Assert.Null(superAdmin.TenantId);
        Assert.True(await userManager.IsInRoleAsync(superAdmin, RoleNames.SuperAdmin));
        Assert.True(await roleManager.RoleExistsAsync(RoleNames.ShopAdmin));
        Assert.NotEmpty(await resultScope.ServiceProvider.GetRequiredService<GroceryDbContext>().Plans.ToListAsync());
        Assert.NotEqual("Strong-Seed-Pass-123!", superAdmin.PasswordHash);
    }

    private static string ReadToken(string body)
    {
        const string marker = "token=";
        var start = body.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        return Uri.UnescapeDataString(body[start..].Split(' ', '\r', '\n')[0]);
    }

    private sealed class RecordingEmailSender : IPlatformEmailSender
    {
        public List<(string Recipient, string Subject, string Body)> Messages { get; } = [];

        public Task SendAsync(string recipientEmail, string subject, string textBody,
            CancellationToken cancellationToken = default)
        {
            Messages.Add((recipientEmail, subject, textBody));
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Audit_log_query_filter_isolated_between_tenants()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var (tenantContext, options) = CreateContext(connection, tenantA);
        await using (var db = new GroceryDbContext(options, tenantContext))
        {
            await db.Database.EnsureCreatedAsync();
            db.AuditLogEntries.Add(new AuditLogEntry { TenantId = tenantA, Action = "Created", EntityType = "Product", Summary = "Product created" });
            await db.SaveChangesAsync();
            Assert.Single(await db.AuditLogEntries.ToListAsync());
            tenantContext.TenantId = tenantB;
            Assert.Empty(await db.AuditLogEntries.ToListAsync());
        }
    }

    private static User TestUser(string email) => new()
    {
        Id = Guid.NewGuid(),
        UserName = email,
        NormalizedUserName = email.ToUpperInvariant(),
        Email = email,
        NormalizedEmail = email.ToUpperInvariant(),
        EmailConfirmed = true,
        SecurityStamp = Guid.NewGuid().ToString("N"),
        DisplayName = email
    };

    private static Plan TestPlan(Guid id) => new()
    {
        Id = id,
        Name = $"Plan-{id:N}",
        MaxProducts = 10,
        MaxDeliveryMen = 1,
        MonthlyPrice = 0,
        FeaturesJson = "{}"
    };

    private static (TestTenantContext Context, DbContextOptions<GroceryDbContext> Options)
        CreateContext(SqliteConnection connection, Guid? tenantId)
    {
        var context = new TestTenantContext { TenantId = tenantId };
        var options = new DbContextOptionsBuilder<GroceryDbContext>().UseSqlite(connection).Options;
        return (context, options);
    }

    private sealed class TestTenantContext : ITenantContext
    {
        public Guid? TenantId { get; set; }
        public string? Subdomain { get; set; }
        public Guid? ActorUserId { get; set; }
        public string? ActorName { get; set; }
        public string? ActorRole { get; set; }
    }
}
