using GrocerySaaS.Domain.Plans;
using GrocerySaaS.Domain.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GrocerySaaS.Infrastructure.Persistence;

/// <summary>Applies migrations and creates essential platform records on first startup.</summary>
public static class DatabaseInitializer
{
    private static readonly Guid StarterPlanId = Guid.Parse("28c21d3e-2f61-42fb-8e6b-b96b5388a4c1");

    public static async Task InitializeAsync(IServiceProvider services, IConfiguration configuration)
    {
        // Production deployments should apply reviewed migrations as a separate release step.
        // Development Compose opts in explicitly; never mutate a live schema just by starting an app.
        if (configuration.GetValue<bool>("Database:ApplyMigrations"))
        {
            await using var migrationScope = services.CreateAsyncScope();
            var db = migrationScope.ServiceProvider.GetRequiredService<GroceryDbContext>();
            await db.Database.MigrateAsync();
        }

        await SeedInitialDataAsync(services, configuration);
    }

    /// <summary>Seeds the starter subscription, built-in roles, and configured platform admin.</summary>
    public static async Task SeedInitialDataAsync(IServiceProvider services, IConfiguration configuration)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GroceryDbContext>();
        await SeedStarterPlanAsync(db);
        await SeedRolesAndSuperAdminAsync(scope.ServiceProvider, configuration);
    }

    private static async Task SeedStarterPlanAsync(GroceryDbContext db)
    {
        if (await db.Plans.AnyAsync(p => p.Name == "Starter")) return;
        db.Plans.Add(new Plan
        {
            Id = StarterPlanId,
            Name = "Starter",
            MaxProducts = 500,
            MaxDeliveryMen = 3,
            MonthlyPrice = 0,
            FeaturesJson = "{\"coupons\":false,\"reports\":true}",
            IsActive = true
        });
        await db.SaveChangesAsync();
    }

    private static async Task SeedRolesAndSuperAdminAsync(IServiceProvider services, IConfiguration configuration)
    {
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var roleName in RoleNames.All)
        {
            if (!await roleManager.RoleExistsAsync(roleName))
            {
                var result = await roleManager.CreateAsync(new IdentityRole<Guid>(roleName));
                EnsureSucceeded(result, $"creating role {roleName}");
            }
        }

        var email = configuration["Seed:SuperAdmin:Email"]?.Trim();
        var password = configuration["Seed:SuperAdmin:Password"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException(
                "Set Seed__SuperAdmin__Email and Seed__SuperAdmin__Password before starting the API. " +
                "Use a unique, strong password and keep it out of source control.");
        }

        var userManager = services.GetRequiredService<UserManager<User>>();
        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            user = new User
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                DisplayName = configuration["Seed:SuperAdmin:DisplayName"] ?? "Platform Owner",
                TenantId = null,
                IsActive = true
            };
            var createResult = await userManager.CreateAsync(user, password);
            EnsureSucceeded(createResult, "creating the initial SuperAdmin account");
        }
        else if (user.TenantId is not null)
        {
            throw new InvalidOperationException(
                "The configured SuperAdmin email already belongs to a shop account. Choose a platform-level email.");
        }

        if (!await userManager.IsInRoleAsync(user, RoleNames.SuperAdmin))
        {
            var roleResult = await userManager.AddToRoleAsync(user, RoleNames.SuperAdmin);
            EnsureSucceeded(roleResult, "assigning the SuperAdmin role");
        }
    }

    private static void EnsureSucceeded(IdentityResult result, string operation)
    {
        if (!result.Succeeded)
        {
            var errors = string.Join("; ", result.Errors.Select(e => $"{e.Code}: {e.Description}"));
            throw new InvalidOperationException($"Identity failed while {operation}: {errors}");
        }
    }
}
