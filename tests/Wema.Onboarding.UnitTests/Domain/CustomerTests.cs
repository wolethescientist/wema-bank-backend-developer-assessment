using Wema.Onboarding.Domain.Customers;
using Wema.Onboarding.UnitTests.TestSupport;

namespace Wema.Onboarding.UnitTests.Domain;

public sealed class CustomerTests
{
    private static Customer NewCustomer() =>
        Customer.Register("+2348031234567", "ada@example.com", "hash", TestData.LagosId, TestData.IkejaId, TestData.Now);

    [Fact]
    public void Register_StartsPendingVerification()
    {
        var customer = NewCustomer();

        customer.Status.ShouldBe(CustomerStatus.PendingVerification);
        customer.IsOnboarded.ShouldBeFalse();
        customer.OnboardedAt.ShouldBeNull();
        customer.CreatedAt.ShouldBe(TestData.Now);
    }

    [Fact]
    public void CompleteOnboarding_MarksCustomerOnboarded()
    {
        var customer = NewCustomer();
        var later = TestData.Now.AddMinutes(2);

        customer.CompleteOnboarding(later);

        customer.Status.ShouldBe(CustomerStatus.Onboarded);
        customer.IsOnboarded.ShouldBeTrue();
        customer.OnboardedAt.ShouldBe(later);
        customer.UpdatedAt.ShouldBe(later);
    }

    [Fact]
    public void CompleteOnboarding_Twice_Throws()
    {
        var customer = NewCustomer();
        customer.CompleteOnboarding(TestData.Now);

        Should.Throw<InvalidOperationException>(() => customer.CompleteOnboarding(TestData.Now));
    }

    [Fact]
    public void UpdatePendingRegistration_ReplacesDetails()
    {
        var customer = NewCustomer();
        var later = TestData.Now.AddMinutes(10);

        customer.UpdatePendingRegistration("new@example.com", "new-hash", TestData.AbiaId, TestData.AbaNorthId, later);

        customer.Email.ShouldBe("new@example.com");
        customer.PasswordHash.ShouldBe("new-hash");
        customer.StateId.ShouldBe(TestData.AbiaId);
        customer.LgaId.ShouldBe(TestData.AbaNorthId);
        customer.UpdatedAt.ShouldBe(later);
    }

    [Fact]
    public void UpdatePendingRegistration_AfterOnboarding_Throws()
    {
        var customer = NewCustomer();
        customer.CompleteOnboarding(TestData.Now);

        Should.Throw<InvalidOperationException>(() =>
            customer.UpdatePendingRegistration("x@example.com", "h", TestData.LagosId, TestData.IkejaId, TestData.Now));
    }

    [Theory]
    [InlineData("", "ada@example.com", "hash")]
    [InlineData("+2348031234567", " ", "hash")]
    [InlineData("+2348031234567", "ada@example.com", "")]
    public void Register_RequiresPhoneEmailAndPasswordHash(string phone, string email, string hash)
    {
        Should.Throw<ArgumentException>(() =>
            Customer.Register(phone, email, hash, TestData.LagosId, TestData.IkejaId, TestData.Now));
    }
}
