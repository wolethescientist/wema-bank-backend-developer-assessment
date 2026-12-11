using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wema.Onboarding.Domain.Otp;

namespace Wema.Onboarding.Infrastructure.Persistence.Configurations;

internal sealed class OtpChallengeConfiguration : IEntityTypeConfiguration<OtpChallenge>
{
    public void Configure(EntityTypeBuilder<OtpChallenge> builder)
    {
        builder.ToTable("OtpChallenges");
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).ValueGeneratedOnAdd();

        builder.Property(o => o.CodeHash).HasMaxLength(32).IsFixedLength().IsRequired();
        builder.Property(o => o.VerificationTokenHash).HasMaxLength(32).IsFixedLength().IsRequired();
        builder.Property(o => o.Status).HasConversion<byte>().IsRequired();
        builder.Property(o => o.RowVersion).IsRowVersion();

        builder.HasOne(o => o.Customer)
            .WithMany()
            .HasForeignKey(o => o.CustomerId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(o => new { o.CustomerId, o.CreatedAt }).IsDescending(false, true);

        builder.Ignore(o => o.RemainingAttempts);
    }
}
