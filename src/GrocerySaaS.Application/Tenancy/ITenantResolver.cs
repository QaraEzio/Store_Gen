namespace GrocerySaaS.Application.Tenancy;

public sealed record ResolvedTenant(Guid Id, string Name, string Subdomain);

/// <summary>Looks up a store by its host-name prefix.</summary>
public interface ITenantResolver
{
    Task<ResolvedTenant?> FindActiveBySubdomainAsync(string subdomain, CancellationToken cancellationToken);
}
