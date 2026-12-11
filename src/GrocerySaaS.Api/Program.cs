using GrocerySaaS.Api.Middleware;
using GrocerySaaS.Api.Management;
using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Users;
using GrocerySaaS.Infrastructure.Persistence;
using GrocerySaaS.Infrastructure.Tenancy;
using GrocerySaaS.Infrastructure.Security;
using GrocerySaaS.Infrastructure.Management;
using GrocerySaaS.Infrastructure.Orders;
using GrocerySaaS.Infrastructure.Payments;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var keyPath = builder.Configuration["DataProtection:KeysPath"] ?? Path.Combine(builder.Environment.ContentRootPath, ".keys");
Directory.CreateDirectory(keyPath);
builder.Services.AddDataProtection().SetApplicationName("GrocerySaaS.ShopAdmin")
    .PersistKeysToFileSystem(new DirectoryInfo(keyPath));
var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("Connection string 'Default' is required.");

builder.Services.AddDbContext<GroceryDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddScoped<ITenantContext, TenantContext>();
builder.Services.AddScoped<ITenantResolver, EfTenantResolver>();
builder.Services.AddScoped<IDbContextFactory<GroceryDbContext>, TenantDbContextFactory>();

builder.Services.AddIdentity<User, IdentityRole<Guid>>(options =>
{
    options.User.RequireUniqueEmail = true;
    options.Password.RequiredLength = 12;
    options.Password.RequireDigit = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireUppercase = true;
    options.Password.RequireNonAlphanumeric = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
})
.AddEntityFrameworkStores<GroceryDbContext>()
.AddDefaultTokenProviders();
builder.Services.AddScoped<IUserClaimsPrincipalFactory<User>, TenantClaimsPrincipalFactory>();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "GroceryShopAdmin";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.LoginPath = "/auth/login";
    options.Events.OnRedirectToLogin = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api")) { context.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; }
        context.Response.Redirect(context.RedirectUri); return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api")) { context.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; }
        context.Response.Redirect(context.RedirectUri); return Task.CompletedTask;
    };
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
});
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("PlatformSuperAdmin", policy => policy.RequireRole(RoleNames.SuperAdmin));
    options.AddPolicy("ShopAdminOnly", policy => policy.RequireRole(RoleNames.ShopAdmin)
        .AddRequirements(new ShopTenantRequirement()));
});
builder.Services.AddScoped<IAuthorizationHandler, ShopTenantAuthorizationHandler>();
builder.Services.AddScoped<StoreManagementService>();
builder.Services.AddScoped<OrderWorkflowService>();
builder.Services.AddScoped<GrocerySaaS.Infrastructure.Storefront.CustomerStorefrontService>();
builder.Services.AddPhase7Payments(builder.Configuration);
builder.Services.AddHealthChecks().AddDbContextCheck<GroceryDbContext>();

var app = builder.Build();
app.UseMiddleware<TenantResolutionMiddleware>();
app.UseAuthentication();
app.UseAuthorization();
app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready");
app.MapGet("/health", () => Results.Redirect("/health/ready"));

app.MapGet("/api/store", (HttpContext context, ITenantContext tenant) =>
    Results.Ok(new { tenant.Subdomain, Name = context.Items["StoreName"] }));
app.MapGet("/api/products", async (GroceryDbContext db, CancellationToken ct) =>
    Results.Ok(await db.Products.AsNoTracking()
        .Select(p => new { p.Id, p.Name, p.Sku, p.Price, p.StockQuantity })
        .ToListAsync(ct)));
app.MapAdminManagementEndpoints();
app.MapOrderWorkflowEndpoints();
app.MapPaymentEndpoints();

await DatabaseInitializer.InitializeAsync(app.Services, app.Configuration);
await app.RunAsync();

public partial class Program { }
