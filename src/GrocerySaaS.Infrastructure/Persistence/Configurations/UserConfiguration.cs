using GrocerySaaS.Domain.Tenants;
using GrocerySaaS.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrocerySaaS.Infrastructure.Persistence.Configurations;

public sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.Property(x => x.DisplayName).HasMaxLength(160).IsRequired();
        builder.Property(x => x.TenantId).IsConcurrencyToken();
        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.DeliveryArea).WithMany()
            .HasForeignKey(x => new { x.TenantId, x.DeliveryAreaId })
            .HasPrincipalKey(a => new { a.TenantId, a.Id }).OnDelete(DeleteBehavior.Restrict);

        // Usernames/emails are unique within each shop; platform accounts are unique globally.
        // These replace Identity's global username index while retaining Identity's lookup indexes.
        builder.HasIndex(x => x.NormalizedUserName).IsUnique(false).HasDatabaseName("UserNameIndex");
        builder.HasIndex(x => new { x.TenantId, x.NormalizedUserName })
            .IsUnique().HasDatabaseName("IX_AspNetUsers_Tenant_NormalizedUserName");
        builder.HasIndex(x => x.NormalizedUserName).IsUnique()
            .HasFilter("\"TenantId\" IS NULL").HasDatabaseName("IX_AspNetUsers_Global_NormalizedUserName");
        builder.HasIndex(x => new { x.TenantId, x.NormalizedEmail })
            .IsUnique().HasDatabaseName("IX_AspNetUsers_Tenant_NormalizedEmail");
        builder.HasIndex(x => x.NormalizedEmail).IsUnique()
            .HasFilter("\"TenantId\" IS NULL").HasDatabaseName("IX_AspNetUsers_Global_NormalizedEmail");
    }
}
