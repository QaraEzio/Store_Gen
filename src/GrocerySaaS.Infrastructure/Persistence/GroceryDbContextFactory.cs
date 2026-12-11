using GrocerySaaS.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace GrocerySaaS.Infrastructure.Persistence;

/// <summary>Lets dotnet-ef create migrations without booting the web host or running seed code.</summary>
public sealed class GroceryDbContextFactory : IDesignTimeDbContextFactory<GroceryDbContext>
{
    public GroceryDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Host=localhost;Port=5432;Database=grocery_saas;Username=grocery;Password=grocery_dev_password";
        var options = new DbContextOptionsBuilder<GroceryDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        return new GroceryDbContext(options, new TenantContext());
    }
}
