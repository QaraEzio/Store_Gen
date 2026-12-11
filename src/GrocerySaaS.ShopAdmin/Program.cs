using System.Net;
using System.Threading.RateLimiting;
using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Users;
using GrocerySaaS.Infrastructure.Persistence;
using GrocerySaaS.Infrastructure.Security;
using GrocerySaaS.Infrastructure.Management;
using GrocerySaaS.Infrastructure.Orders;
using GrocerySaaS.Infrastructure.Payments;
using GrocerySaaS.Infrastructure.Tenancy;
using GrocerySaaS.ShopAdmin;
using GrocerySaaS.ShopAdmin.Components;
using GrocerySaaS.ShopAdmin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var keyPath = builder.Configuration["DataProtection:KeysPath"] ?? Path.Combine(builder.Environment.ContentRootPath, ".keys");
Directory.CreateDirectory(keyPath);
builder.Services.AddDataProtection().SetApplicationName("GrocerySaaS.ShopAdmin")
    .PersistKeysToFileSystem(new DirectoryInfo(keyPath));
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    if (IPAddress.TryParse(builder.Configuration["ReverseProxy:KnownProxy"], out var proxy)) options.KnownProxies.Add(proxy);
});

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
    options.Lockout.AllowedForNewUsers = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
}).AddEntityFrameworkStores<GroceryDbContext>().AddDefaultTokenProviders();
builder.Services.AddScoped<IUserClaimsPrincipalFactory<User>, TenantClaimsPrincipalFactory>();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "GroceryShopAdmin";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.LoginPath = "/auth/login";
    options.AccessDeniedPath = "/auth/login?denied=1";
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
});
builder.Services.AddAuthorization(options => options.AddPolicy("ShopAdminOnly", policy =>
    policy.RequireRole(RoleNames.ShopAdmin).AddRequirements(new ShopTenantRequirement())));
builder.Services.AddScoped<IAuthorizationHandler, ShopTenantAuthorizationHandler>();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddRazorPages();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddAntiforgery();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
});
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<CircuitHandler, ShopAdminCircuitHandler>();
builder.Services.AddScoped<ShopAdminService>();
builder.Services.AddScoped<StoreManagementService>();
builder.Services.AddPhase7Payments(builder.Configuration);
builder.Services.AddScoped<OrderWorkflowService>();
builder.Services.AddScoped<StoreImageStorage>();
builder.Services.AddScoped<StoreThemeState>();
builder.Services.AddScoped<Phase8ReportService>();
builder.Services.AddHealthChecks().AddDbContextCheck<GroceryDbContext>("database");

var app = builder.Build();
app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment()) { app.UseExceptionHandler("/error"); app.UseHsts(); app.UseHttpsRedirection(); }
app.Use(async (context, next) =>
{
    context.Response.Headers["Referrer-Policy"] = "same-origin";
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
    await next();
});
app.UseRouting();
app.UseRateLimiter();
app.UseMiddleware<TenantResolutionMiddleware>();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.MapRazorPages();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready");
app.MapGet("/health", () => Results.Redirect("/health/ready"));
app.MapPhase8Endpoints();
await app.RunAsync();

public partial class Program { }
