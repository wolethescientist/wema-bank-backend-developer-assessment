using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wema.Onboarding.Domain.Customers;
using Wema.Onboarding.Domain.Locations;

namespace Wema.Onboarding.Infrastructure.Persistence.Configurations;

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.ToTable("Customers");
        builder.HasKey(c => c.Id);

        // EF generates SQL Server-friendly sequential GUIDs, avoiding clustered index fragmentation.
        builder.Property(c => c.Id).ValueGeneratedOnAdd();

        builder.Property(c => c.PhoneNumber).HasMaxLength(14).IsUnicode(false).IsRequired();
        builder.Property(c => c.Email).HasMaxLength(254).IsRequired();
        builder.Property(c => c.PasswordHash).HasMaxLength(256).IsUnicode(false).IsRequired();
        builder.Property(c => c.Status).HasConversion<byte>().IsRequired();
        builder.Property(c => c.RowVersion).IsRowVersion();

        builder.HasIndex(c => c.PhoneNumber).IsUnique();
        builder.HasIndex(c => c.Email).IsUnique();

        // Serves "onboarded customers, newest first" without a sort.
        builder.HasIndex(c => new { c.Status, c.OnboardedAt, c.Id }).IsDescending(false, true, false);

        builder.HasOne(c => c.State)
            .WithMany()
            .HasForeignKey(c => c.StateId)
            .OnDelete(DeleteBehavior.Restrict);

        // Composite FK (LgaId, StateId) -> Lgas(Id, StateId): the database itself guarantees the
        // LGA belongs to the customer's state, backing up the application-level check.
        builder.HasOne(c => c.Lga)
            .WithMany()
            .HasForeignKey(c => new { c.LgaId, c.StateId })
            .HasPrincipalKey(l => new { l.Id, l.StateId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.Ignore(c => c.IsOnboarded);
    }
}
