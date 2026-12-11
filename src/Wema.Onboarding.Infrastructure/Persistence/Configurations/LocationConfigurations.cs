using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wema.Onboarding.Domain.Locations;
using Wema.Onboarding.Infrastructure.Persistence.Seed;

namespace Wema.Onboarding.Infrastructure.Persistence.Configurations;

internal sealed class StateConfiguration : IEntityTypeConfiguration<State>
{
    public void Configure(EntityTypeBuilder<State> builder)
    {
        builder.ToTable("States");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Name).HasMaxLength(64).IsRequired();
        builder.Property(s => s.Code).HasMaxLength(2).IsUnicode(false).IsFixedLength().IsRequired();

        builder.HasIndex(s => s.Name).IsUnique();
        builder.HasIndex(s => s.Code).IsUnique();

        builder.Navigation(s => s.Lgas).HasField("_lgas").UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasData(LocationSeedData.States.Select(s => new { s.Id, s.Name, s.Code }));
    }
}

internal sealed class LgaConfiguration : IEntityTypeConfiguration<Lga>
{
    public void Configure(EntityTypeBuilder<Lga> builder)
    {
        builder.ToTable("Lgas");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.Name).HasMaxLength(64).IsRequired();

        builder.HasOne(l => l.State)
            .WithMany(s => s.Lgas)
            .HasForeignKey(l => l.StateId)
            .OnDelete(DeleteBehavior.Restrict);

        // LGA names repeat across states (e.g. Surulere, Irepodun), so uniqueness is per state.
        builder.HasIndex(l => new { l.StateId, l.Name }).IsUnique();

        // (Id, StateId) is the target of the customer's composite foreign key; see CustomerConfiguration.
        builder.HasAlternateKey(l => new { l.Id, l.StateId });

        builder.HasData(LocationSeedData.States.SelectMany(
            s => s.Lgas,
            (state, lga) => new { lga.Id, lga.Name, StateId = state.Id }));
    }
}
