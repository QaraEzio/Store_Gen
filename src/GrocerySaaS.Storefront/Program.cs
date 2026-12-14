using System.Net;
using System.Threading.RateLimiting;
using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Application.Payments;
using GrocerySaaS.Domain.Users;
using GrocerySaaS.Infrastructure.Persistence;
using GrocerySaaS.Infrastructure.Security;
using GrocerySaaS.Infrastructure.Storefront;
using GrocerySaaS.Infrastructure.Orders;
using GrocerySaaS.Infrastructure.Payments;
using GrocerySaaS.Infrastructure.Tenancy;
using GrocerySaaS.Storefront;
using GrocerySaaS.Storefront.Components;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);
var keyPath = builder.Configuration["DataProtection:KeysPath"] ?? Path.Combine(builder.Environment.ContentRootPath, ".keys");
Directory.CreateDirectory(keyPath);
builder.Services.AddDataProtection().SetApplicationName("GrocerySaaS.CustomerStorefront")
    .PersistKeysToFileSystem(new DirectoryInfo(keyPath));
var demoMode = builder.Environment.IsDevelopment() && builder.Configuration.GetValue<bool>("Storefront:DemoMode");
var connectionString = builder.Configuration.GetConnectionString("Default");
if (!demoMode && string.IsNullOrWhiteSpace(connectionString))
    throw new InvalidOperationException("Connection string 'Default' is required.");
if (demoMode) Directory.CreateDirectory(Path.Combine(builder.Environment.ContentRootPath, ".local"));
builder.Services.AddDbContext<GroceryDbContext>(options =>
{
    if (demoMode) options.UseSqlite($"Data Source={Path.Combine(builder.Environment.ContentRootPath, ".local", "storefront-demo.db")}");
    else options.UseNpgsql(connectionString!);
});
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
    options.Cookie.Name = "GroceryCustomer";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.LoginPath = "/account/login";
    options.AccessDeniedPath = "/account/login";
    options.ExpireTimeSpan = TimeSpan.FromDays(14);
    options.SlidingExpiration = true;
});
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddRazorPages();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddAntiforgery();
builder.Services.AddHttpContextAccessor();
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    if (IPAddress.TryParse(builder.Configuration["ReverseProxy:KnownProxy"], out var proxy)) options.KnownProxies.Add(proxy);
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    foreach (var policy in new[] { "customer-login", "customer-register" })
        options.AddPolicy(policy, context => RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true }));
});
builder.Services.AddScoped<CustomerStorefrontService>();
builder.Services.AddScoped<OrderWorkflowService>();
builder.Services.AddPhase7Payments(builder.Configuration);
builder.Services.AddScoped<StorefrontUiState>();
builder.Services.AddScoped<CircuitHandler, StorefrontCircuitHandler>();

builder.Services.AddHealthChecks().AddDbContextCheck<GroceryDbContext>("database");

var storefrontWebRoot = builder.Environment.WebRootPath;
if (string.IsNullOrWhiteSpace(storefrontWebRoot))
    storefrontWebRoot = Path.Combine(builder.Environment.ContentRootPath, "wwwroot");
var tenantLogoDirectory = builder.Configuration["Storefront:TenantLogoDirectory"];
if (string.IsNullOrWhiteSpace(tenantLogoDirectory))
    tenantLogoDirectory = Path.Combine(storefrontWebRoot, "uploads", "tenant-logos");
else if (!Path.IsPathRooted(tenantLogoDirectory))
    tenantLogoDirectory = Path.Combine(builder.Environment.ContentRootPath, tenantLogoDirectory);
tenantLogoDirectory = Path.GetFullPath(tenantLogoDirectory);
if (!Directory.Exists(tenantLogoDirectory)) Directory.CreateDirectory(tenantLogoDirectory);

var app = builder.Build();
app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.Use(async (context, next) =>
{
    context.Response.Headers["Referrer-Policy"] = "same-origin";
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
    await next();
});
app.UseRouting();
app.UseRateLimiter();
app.UseMiddleware<StorefrontTenantResolutionMiddleware>();
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(tenantLogoDirectory),
    RequestPath = "/uploads/tenant-logos"
});
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.MapRazorPages();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready");
app.MapGet("/health", () => Results.Redirect("/health/ready"));
app.MapGet("/orders/{orderId:guid}/invoice.pdf", async (Guid orderId, HttpContext context, IPaymentService payments, CancellationToken ct) =>
{
    if (!Guid.TryParse(context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var customerId))
        return Results.Forbid();
    try
    {
        var bytes = await payments.GetInvoicePdfAsync(customerId, orderId, ct);
        return bytes is null ? Results.NotFound() : Results.File(bytes, "application/pdf", $"invoice-{orderId:N}.pdf");
    }
    catch (UnauthorizedAccessException) { return Results.Forbid(); }
}).RequireAuthorization(policy => policy.RequireRole(RoleNames.Customer));
if (demoMode) await DemoStorefrontSeeder.InitializeAsync(app.Services);
app.Run();

public partial class Program { }
