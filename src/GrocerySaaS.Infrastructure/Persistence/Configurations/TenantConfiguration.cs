using GrocerySaaS.Domain.Plans;
using GrocerySaaS.Domain.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GrocerySaaS.Infrastructure.Persistence.Configurations;

public sealed class TenantConfiguration : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> builder)
    {
        builder.ToTable("tenants");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(120).IsRequired();
        builder.Property(x => x.Subdomain).HasMaxLength(63).IsRequired();
        builder.Property(x => x.Subdomain).HasConversion(v => v.ToLowerInvariant(), v => v);
        builder.Property(x => x.LogoPath).HasMaxLength(500);
        builder.Property(x => x.PrimaryColor).HasMaxLength(7).IsRequired();
        builder.Property(x => x.SecondaryColor).HasMaxLength(7).IsRequired();
        builder.Property(x => x.Currency).HasMaxLength(3).IsRequired();
        builder.Property(x => x.ContactEmail).HasMaxLength(254);
        builder.Property(x => x.ContactPhone).HasMaxLength(40);
        builder.HasIndex(x => x.Subdomain).IsUnique();
        builder.HasOne<Plan>().WithMany().HasForeignKey(x => x.PlanId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
