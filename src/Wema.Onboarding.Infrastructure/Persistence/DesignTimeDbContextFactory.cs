using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Wema.Onboarding.Infrastructure.Persistence;

/// <summary>
/// Used only by the <c>dotnet ef</c> tooling. Adding migrations needs no database; to apply them,
/// pass <c>--connection</c> or set <c>ConnectionStrings__OnboardingDb</c>.
/// </summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<OnboardingDbContext>
{
    public OnboardingDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__OnboardingDb")
            ?? "Server=localhost,1433;Database=WemaOnboarding;Integrated Security=false;TrustServerCertificate=true";

        var options = new DbContextOptionsBuilder<OnboardingDbContext>()
            .UseSqlServer(connectionString)
            .Options;

        return new OnboardingDbContext(options);
    }
}
