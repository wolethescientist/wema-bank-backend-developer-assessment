using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Wema.Onboarding.Application.Abstractions;
using Wema.Onboarding.Domain.Customers;
using Wema.Onboarding.Domain.Locations;
using Wema.Onboarding.Domain.Otp;

namespace Wema.Onboarding.Infrastructure.Persistence;

/// <summary>EF Core context; also the unit of work that commits each request's changes atomically.</summary>
public sealed class OnboardingDbContext(DbContextOptions<OnboardingDbContext> options) : DbContext(options), IUnitOfWork
{
    // SQL Server error numbers for unique index / unique constraint violations.
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    public DbSet<Customer> Customers => Set<Customer>();

    public DbSet<OtpChallenge> OtpChallenges => Set<OtpChallenge>();

    public DbSet<State> States => Set<State>();

    public DbSet<Lga> Lgas => Set<Lga>();

    async Task IUnitOfWork.SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException("The record was modified by another request.", ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: UniqueIndexViolation or UniqueConstraintViolation })
        {
            throw new DuplicateRecordException("A record with the same unique value already exists.", ex);
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(OnboardingDbContext).Assembly);
}
