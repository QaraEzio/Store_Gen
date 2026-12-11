using System.Security.Claims;
using GrocerySaaS.Application.Orders;
using GrocerySaaS.Domain.Users;
using GrocerySaaS.Infrastructure.Orders;

namespace GrocerySaaS.Api.Management;

public static class OrderWorkflowEndpoints
{
    public static IEndpointRouteBuilder MapOrderWorkflowEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/shop/orders").RequireAuthorization("ShopAdminOnly");
        admin.MapGet("", async (OrderWorkflowService service, string? status, string? search, CancellationToken ct) =>
            Results.Ok(await service.GetAdminOrdersAsync(status, search, ct)));
        admin.MapGet("/{orderId:guid}", async (Guid orderId, OrderWorkflowService service, CancellationToken ct) =>
        {
            var order = await service.GetAdminOrderAsync(orderId, ct);
            return order is null ? Results.NotFound() : Results.Ok(order);
        });
        admin.MapGet("/delivery-people", async (OrderWorkflowService service, CancellationToken ct) =>
            Results.Ok(await service.GetActiveDeliveryMenAsync(ct)));
        admin.MapPut("/{orderId:guid}/delivery-person", async (Guid orderId, AssignDeliveryManRequest request,
            ClaimsPrincipal principal, OrderWorkflowService service, CancellationToken ct) =>
            await Run(async () => Results.Ok(await service.AssignDeliveryManAsync(orderId, request.DeliveryManId,
                UserId(principal), request.Note, ct))));
        admin.MapPut("/{orderId:guid}/status", async (Guid orderId, ChangeOrderStatusRequest request,
            ClaimsPrincipal principal, OrderWorkflowService service, CancellationToken ct) =>
            await Run(async () => Results.Ok(await service.ChangeAdminStatusAsync(orderId, request.Status,
                UserId(principal), request.Note, ct))));

        var driver = app.MapGroup("/api/delivery/orders").RequireAuthorization(policy => policy.RequireRole(RoleNames.DeliveryMan));
        driver.MapGet("", async (ClaimsPrincipal principal, OrderWorkflowService service,
            bool? includeHistory, CancellationToken ct) =>
            Results.Ok(await service.GetAssignedOrdersAsync(UserId(principal), includeHistory != true, ct)));
        driver.MapGet("/{orderId:guid}", async (Guid orderId, ClaimsPrincipal principal,
            OrderWorkflowService service, CancellationToken ct) =>
        {
            var order = await service.GetAssignedOrderAsync(UserId(principal), orderId, ct);
            return order is null ? Results.NotFound() : Results.Ok(order);
        });
        driver.MapPut("/{orderId:guid}/status", async (Guid orderId, DriverOrderActionRequest request,
            ClaimsPrincipal principal, OrderWorkflowService service, CancellationToken ct) =>
            await Run(async () => Results.Ok(await service.ChangeDriverStatusAsync(UserId(principal), orderId,
                request.Status, request.FailureReason, ct))));

        var customer = app.MapGroup("/api/customer/orders").RequireAuthorization(policy => policy.RequireRole(RoleNames.Customer));
        customer.MapGet("/{orderId:guid}/tracking", async (Guid orderId, ClaimsPrincipal principal,
            GrocerySaaS.Infrastructure.Storefront.CustomerStorefrontService service, CancellationToken ct) =>
        {
            var result = await service.GetOrderTrackingAsync(UserId(principal), orderId, ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });
        return app;
    }

    private static Guid UserId(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : Guid.Empty;

    private static async Task<IResult> Run(Func<Task<IResult>> action)
    {
        try { return await action(); }
        catch (KeyNotFoundException ex) { return Results.NotFound(new { error = ex.Message }); }
        catch (UnauthorizedAccessException) { return Results.Forbid(); }
        catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
    }
}
