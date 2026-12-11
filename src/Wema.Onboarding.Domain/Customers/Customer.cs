using Wema.Onboarding.Domain.Locations;

namespace Wema.Onboarding.Domain.Customers;

/// <summary>
/// A customer going through (or having completed) onboarding.
/// State changes only happen through the methods below so the lifecycle rules live in one place.
/// </summary>
public sealed class Customer
{
    // Required by EF Core for materialisation.
    private Customer()
    {
    }

    private Customer(string phoneNumber, string email, string passwordHash, int stateId, int lgaId, DateTimeOffset now)
    {
        PhoneNumber = phoneNumber;
        Email = email;
        PasswordHash = passwordHash;
        StateId = stateId;
        LgaId = lgaId;
        Status = CustomerStatus.PendingVerification;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid Id { get; private set; }

    /// <summary>Phone number in E.164 format, e.g. <c>+2348031234567</c>.</summary>
    public string PhoneNumber { get; private set; } = null!;

    /// <summary>Normalised (trimmed, lower-case) email address.</summary>
    public string Email { get; private set; } = null!;

    public string PasswordHash { get; private set; } = null!;

    public int StateId { get; private set; }

    public State? State { get; private set; }

    public int LgaId { get; private set; }

    public Lga? Lga { get; private set; }

    public CustomerStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? OnboardedAt { get; private set; }

    /// <summary>Optimistic concurrency token (SQL Server <c>rowversion</c>).</summary>
    public byte[] RowVersion { get; private set; } = [];

    public bool IsOnboarded => Status == CustomerStatus.Onboarded;

    /// <summary>Starts a new onboarding. The customer stays pending until their phone number is verified.</summary>
    public static Customer Register(
        string phoneNumber,
        string email,
        string passwordHash,
        int stateId,
        int lgaId,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(phoneNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        return new Customer(phoneNumber, email, passwordHash, stateId, lgaId, now);
    }

    /// <summary>
    /// Replaces the details of a registration that was never verified, e.g. when the customer
    /// abandons the OTP step and starts again with the same phone number.
    /// </summary>
    public void UpdatePendingRegistration(string email, string passwordHash, int stateId, int lgaId, DateTimeOffset now)
    {
        EnsurePending();
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        Email = email;
        PasswordHash = passwordHash;
        StateId = stateId;
        LgaId = lgaId;
        UpdatedAt = now;
    }

    /// <summary>Marks onboarding as complete once the phone number has been verified.</summary>
    public void CompleteOnboarding(DateTimeOffset now)
    {
        EnsurePending();

        Status = CustomerStatus.Onboarded;
        OnboardedAt = now;
        UpdatedAt = now;
    }

    private void EnsurePending()
    {
        if (Status != CustomerStatus.PendingVerification)
        {
            throw new InvalidOperationException($"Customer is already {Status}; only pending registrations can change.");
        }
    }
}
