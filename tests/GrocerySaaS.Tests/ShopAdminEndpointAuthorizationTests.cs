using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using GrocerySaaS.Api.Management;
using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Users;
using GrocerySaaS.Infrastructure.Security;
using GrocerySaaS.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace GrocerySaaS.Tests;

public sealed class ShopAdminEndpointAuthorizationTests
{
    private static readonly Guid RequestTenantId = Guid.Parse("bff4a2a9-9f62-4cd7-9d5f-8da576d5c280");

    [Theory]
    [InlineData(RoleNames.DeliveryMan)]
    [InlineData(RoleNames.Customer)]
    public async Task Non_shop_admin_roles_are_forbidden_from_all_management_endpoint_groups(string role)
    {
        using var host = await new HostBuilder().ConfigureWebHost(web =>
        {
            web.UseTestServer();
            web.ConfigureServices(services =>
            {
                services.AddRouting();
                services.AddSingleton<ITenantContext>(new StaticTenantContext(RequestTenantId));
                services.AddAuthentication("TestHeader")
                    .AddScheme<AuthenticationSchemeOptions, RoleHeaderAuthenticationHandler>("TestHeader", _ => { });
                services.AddAuthorization(options => options.AddPolicy("ShopAdminOnly", policy =>
                    policy.RequireRole(RoleNames.ShopAdmin).AddRequirements(new ShopTenantRequirement())));
                services.AddSingleton<IAuthorizationHandler, ShopTenantAuthorizationHandler>();
                services.AddScoped<GrocerySaaS.Infrastructure.Management.StoreManagementService>();
            });
            web.Configure(app =>
            {
                app.UseRouting();
                app.UseAuthentication();
                app.UseAuthorization();
                app.UseEndpoints(endpoints => endpoints.MapAdminManagementEndpoints());
            });
        }).StartAsync();

        var client = host.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Test-Role", role);
        var customerId = Guid.NewGuid();
        var areaId = Guid.NewGuid();
        var deliveryId = Guid.NewGuid();
        var calls = new (HttpMethod Method, string Path, object? Body)[]
        {
            (HttpMethod.Get, "/api/admin/delivery-men", null),
            (HttpMethod.Post, "/api/admin/delivery-men", new { displayName = "Test", email = "delivery@example.test" }),
            (HttpMethod.Put, $"/api/admin/delivery-men/{deliveryId}", new { displayName = "Test", email = "delivery@example.test" }),
            (HttpMethod.Post, $"/api/admin/delivery-men/{deliveryId}/deactivate", null),
            (HttpMethod.Post, $"/api/admin/delivery-men/{deliveryId}/activate", null),
            (HttpMethod.Get, "/api/admin/delivery-areas", null),
            (HttpMethod.Post, "/api/admin/delivery-areas", new { name = "Central", deliveryFee = 2m, minimumOrderAmount = 10m }),
            (HttpMethod.Put, $"/api/admin/delivery-areas/{areaId}", new { name = "Central", deliveryFee = 2m, minimumOrderAmount = 10m }),
            (HttpMethod.Get, "/api/admin/customers", null),
            (HttpMethod.Get, $"/api/admin/customers/{customerId}/orders", null),
            (HttpMethod.Post, $"/api/admin/customers/{customerId}/block", null),
            (HttpMethod.Post, $"/api/admin/customers/{customerId}/unblock", null)
        };

        foreach (var (method, path, body) in calls)
        {
            using var request = new HttpRequestMessage(method, path);
            if (body is not null) request.Content = JsonContent.Create(body);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

    private sealed class StaticTenantContext(Guid tenantId) : ITenantContext
    {
        public Guid? TenantId { get; set; } = tenantId;
        public string? Subdomain { get; set; } = "test-shop";
        public Guid? ActorUserId { get; set; }
        public string? ActorName { get; set; }
        public string? ActorRole { get; set; }
    }

    private sealed class RoleHeaderAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var role = Request.Headers["X-Test-Role"].ToString();
            if (string.IsNullOrWhiteSpace(role)) return Task.FromResult(AuthenticateResult.NoResult());
            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString("D")),
                new Claim(ClaimTypes.Name, "test@example.test"),
                new Claim(ClaimTypes.Role, role),
                new Claim("tenant_id", RequestTenantId.ToString("D")),
                new Claim("shop_active", "true")
            };
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
