using GrocerySaaS.Application.Management;
using GrocerySaaS.Infrastructure.Management;
using Microsoft.AspNetCore.Authorization;

namespace GrocerySaaS.Api.Management;

/// <summary>Tenant-scoped account and delivery configuration endpoints, restricted to ShopAdmin.</summary>
public static class AdminManagementEndpoints
{
    public static RouteGroupBuilder MapAdminManagementEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/admin").RequireAuthorization("ShopAdminOnly");

        group.MapGet("/delivery-men", (StoreManagementService service, CancellationToken ct) =>
            Run(async () => Results.Ok(await service.GetDeliveryMenAsync(ct))));
        group.MapPost("/delivery-men", (DeliveryManDraft draft, StoreManagementService service, CancellationToken ct) =>
            Run(async () => Results.Ok(await service.CreateDeliveryManAsync(draft, ct))));
        group.MapPut("/delivery-men/{id:guid}", (Guid id, DeliveryManDraft draft, StoreManagementService service, CancellationToken ct) =>
            Run(async () => Results.Ok(await service.UpdateDeliveryManAsync(id, draft, ct))));
        group.MapPost("/delivery-men/{id:guid}/deactivate", (Guid id, StoreManagementService service, CancellationToken ct) =>
            Run(async () => Results.Ok(await service.SetDeliveryManActiveAsync(id, false, ct))));
        group.MapPost("/delivery-men/{id:guid}/activate", (Guid id, StoreManagementService service, CancellationToken ct) =>
            Run(async () => Results.Ok(await service.SetDeliveryManActiveAsync(id, true, ct))));

        group.MapGet("/delivery-areas", (StoreManagementService service, CancellationToken ct) =>
            Run(async () => Results.Ok(await service.GetDeliveryAreasAsync(ct))));
        group.MapPost("/delivery-areas", (DeliveryAreaDraft draft, StoreManagementService service, CancellationToken ct) =>
            Run(async () => Results.Ok(await service.SaveDeliveryAreaAsync(draft, ct))));
        group.MapPut("/delivery-areas/{id:guid}", (Guid id, DeliveryAreaDraft draft, StoreManagementService service, CancellationToken ct) =>
        {
            draft.Id = id;
            return Run(async () => Results.Ok(await service.SaveDeliveryAreaAsync(draft, ct)));
        });

        group.MapGet("/customers", (string? search, StoreManagementService service, CancellationToken ct) =>
            Run(async () => Results.Ok(await service.GetCustomersAsync(search, ct))));
        group.MapGet("/customers/{id:guid}/orders", (Guid id, StoreManagementService service, CancellationToken ct) =>
            Run(async () => Results.Ok(await service.GetCustomerOrderHistoryAsync(id, ct))));
        group.MapPost("/customers/{id:guid}/block", (Guid id, StoreManagementService service, CancellationToken ct) =>
            Run(async () => Results.Ok(await service.SetCustomerBlockedAsync(id, true, ct))));
        group.MapPost("/customers/{id:guid}/unblock", (Guid id, StoreManagementService service, CancellationToken ct) =>
            Run(async () => Results.Ok(await service.SetCustomerBlockedAsync(id, false, ct))));

        return group;
    }

    private static async Task<IResult> Run(Func<Task<IResult>> operation)
    {
        try { return await operation(); }
        catch (KeyNotFoundException ex) { return Results.NotFound(new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
    }
}
