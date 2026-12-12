using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Wema.Onboarding.Application.Abstractions;
using Wema.Onboarding.Application.Banks;
using Wema.Onboarding.Application.Common;
using Wema.Onboarding.Application.Customers;
using Wema.Onboarding.Application.Locations;
using Wema.Onboarding.Domain.Customers;
using Wema.Onboarding.Infrastructure.Persistence;

namespace Wema.Onboarding.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class OnboardingApiTests(OnboardingApiFactory factory)
{
    private const int LagosId = 25;
    private const int IkejaId = 516;
    private const int AbiaId = 1;

    private readonly HttpClient _client = factory.CreateClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonSerializerOptions Json => OnboardingApiFactory.Json;

    /// <summary>A fresh valid number per test, so tests sharing the database never collide.</summary>
    private static string NewPhone() => "080" + RandomNumberGenerator.GetInt32(10_000_000, 99_999_999);

    private static OnboardCustomerRequest NewRequest(string phone, int stateId = LagosId, int lgaId = IkejaId) => new()
    {
        PhoneNumber = phone,
        Email = $"user{phone}@example.com",
        Password = "Str0ng!Passw0rd",
        StateId = stateId,
        LgaId = lgaId,
    };

    private async Task<OtpDispatchResponse> StartAsync(OnboardCustomerRequest request)
    {
        var response = await _client.PostAsJsonAsync("/api/v1/customers/onboarding", request, Json, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        return (await response.Content.ReadFromJsonAsync<OtpDispatchResponse>(Json, Ct))!;
    }

    private Task<HttpResponseMessage> VerifyAsync(string phone, string verificationToken, string otp) =>
        _client.PostAsJsonAsync(
            "/api/v1/customers/onboarding/verify-otp",
            new VerifyOtpRequest { PhoneNumber = phone, VerificationToken = verificationToken, Otp = otp },
            Json,
            Ct);

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response)
    {
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    [Fact]
    public async Task FullOnboardingFlow_PendingUntilOtpVerified_ThenListed()
    {
        var phone = NewPhone();

        var started = await StartAsync(NewRequest(phone));
        started.Status.ShouldBe(CustomerStatus.PendingVerification);
        started.DevelopmentOtp.ShouldNotBeNullOrEmpty();

        // Not onboarded yet: invisible to the customer endpoints.
        (await _client.GetAsync($"/api/v1/customers/{started.CustomerId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var verify = await VerifyAsync(phone, started.VerificationToken, started.DevelopmentOtp!);
        verify.StatusCode.ShouldBe(HttpStatusCode.OK);
        var customer = (await verify.Content.ReadFromJsonAsync<CustomerResponse>(Json, Ct))!;
        customer.Id.ShouldBe(started.CustomerId);
        customer.Status.ShouldBe(CustomerStatus.Onboarded);
        customer.PhoneNumber.ShouldBe("+234" + phone[1..]);
        customer.State.ShouldBe(new LocationReference(LagosId, "Lagos"));
        customer.Lga.ShouldBe(new LocationReference(IkejaId, "Ikeja"));

        var fetched = await _client.GetFromJsonAsync<CustomerResponse>($"/api/v1/customers/{customer.Id}", Json, Ct);
        fetched.ShouldBe(customer);

        var page = await _client.GetFromJsonAsync<PagedResponse<CustomerResponse>>("/api/v1/customers?page=1&pageSize=100", Json, Ct);
        page!.Items.ShouldContain(c => c.Id == customer.Id);
        page.Items.ShouldAllBe(c => c.Status == CustomerStatus.Onboarded);
    }

    [Fact]
    public async Task Onboarding_WithLgaFromAnotherState_IsRejected()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/v1/customers/onboarding", NewRequest(NewPhone(), stateId: AbiaId, lgaId: IkejaId), Json, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await ProblemAsync(response);
        problem.GetProperty("code").GetString().ShouldBe("location.lga_not_in_state");
        problem.GetProperty("errors").GetProperty("lgaId")[0].GetString().ShouldBe("'Ikeja' is not an LGA in Abia State.");
    }

    [Fact]
    public async Task Onboarding_WithInvalidFields_ReturnsAllValidationErrors()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/v1/customers/onboarding",
            new { phoneNumber = "123", email = "nope", password = "weak", stateId = 0, lgaId = 0 },
            Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var errors = (await ProblemAsync(response)).GetProperty("errors");
        foreach (var field in new[] { "phoneNumber", "email", "password", "stateId", "lgaId" })
        {
            errors.TryGetProperty(field, out _).ShouldBeTrue(field);
        }
    }

    [Fact]
    public async Task Onboarding_AnAlreadyOnboardedPhone_ReturnsConflict()
    {
        var phone = NewPhone();
        var started = await StartAsync(NewRequest(phone));
        (await VerifyAsync(phone, started.VerificationToken, started.DevelopmentOtp!)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var again = await _client.PostAsJsonAsync("/api/v1/customers/onboarding", NewRequest(phone), Json, Ct);

        again.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ProblemAsync(again)).GetProperty("code").GetString().ShouldBe("customer.phone_already_registered");
    }

    [Fact]
    public async Task Verify_WithWrongOtp_ReturnsBadRequest_AndKeepsCustomerPending()
    {
        var phone = NewPhone();
        var started = await StartAsync(NewRequest(phone));
        var wrongOtp = started.DevelopmentOtp == "000000" ? "111111" : "000000";

        var response = await VerifyAsync(phone, started.VerificationToken, wrongOtp);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ProblemAsync(response)).GetProperty("code").GetString().ShouldBe("otp.invalid");
        (await _client.GetAsync($"/api/v1/customers/{started.CustomerId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Verify_WithTheCorrectOtpButAnotherSessionsToken_IsRejected()
    {
        var phone = NewPhone();
        var started = await StartAsync(NewRequest(phone));
        var otherSession = await StartAsync(NewRequest(NewPhone()));

        var response = await VerifyAsync(phone, otherSession.VerificationToken, started.DevelopmentOtp!);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ProblemAsync(response)).GetProperty("code").GetString().ShouldBe("otp.verification_token_mismatch");
        (await _client.GetAsync($"/api/v1/customers/{started.CustomerId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ResendOtp_WithinCooldown_Returns429WithRetryAfter()
    {
        var phone = NewPhone();
        var started = await StartAsync(NewRequest(phone));

        var response = await _client.PostAsJsonAsync(
            "/api/v1/customers/onboarding/resend-otp",
            new ResendOtpRequest { PhoneNumber = phone, VerificationToken = started.VerificationToken },
            Json,
            Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter.ShouldNotBeNull();
        (await ProblemAsync(response)).GetProperty("code").GetString().ShouldBe("otp.resend_too_soon");
    }

    [Fact]
    public async Task Customers_WithInvalidPaging_ReturnsBadRequest()
    {
        var response = await _client.GetAsync("/api/v1/customers?page=0&pageSize=500", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task States_AndLgas_ComeFromTheSeededDatabase()
    {
        var states = await _client.GetFromJsonAsync<List<StateResponse>>("/api/v1/states", Json, Ct);
        states!.Count.ShouldBe(37);
        states.ShouldContain(new StateResponse(LagosId, "Lagos", "LA"));

        var lgas = await _client.GetFromJsonAsync<List<LgaResponse>>($"/api/v1/states/{LagosId}/lgas", Json, Ct);
        lgas!.Count.ShouldBe(20);
        lgas.ShouldContain(new LgaResponse(IkejaId, "Ikeja"));

        var unknownState = await _client.GetAsync("/api/v1/states/999/lgas", Ct);
        unknownState.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        unknownState.Headers.CacheControl!.NoStore.ShouldBeTrue();
        unknownState.Headers.CacheControl.Public.ShouldBeFalse();
    }

    [Fact]
    public async Task Banks_AreServedFromTheDirectory_AndFromTheLastKnownListDuringAnOutage()
    {
        var cache = factory.Services.GetRequiredService<HybridCache>();

        await cache.RemoveAsync("banks:all:v1", Ct);
        var banks = await _client.GetFromJsonAsync<List<BankResponse>>("/api/v1/banks", Json, Ct);
        banks!.Select(b => b.BankCode).ShouldBe(["035", "044"]);

        try
        {
            factory.Banks.Fail = true;
            await cache.RemoveAsync("banks:all:v1", Ct);

            var duringOutage = await _client.GetFromJsonAsync<List<BankResponse>>("/api/v1/banks", Json, Ct);

            duringOutage!.Select(b => b.BankCode).ShouldBe(["035", "044"]);
        }
        finally
        {
            factory.Banks.Fail = false;
            await cache.RemoveAsync("banks:all:v1", Ct);
        }
    }

    [Fact]
    public async Task HealthChecks_ReportReady()
    {
        (await _client.GetAsync("/health/live", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await _client.GetAsync("/health/ready", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Database_RejectsACustomerWhoseLgaIsNotInTheirState()
    {
        // Bypasses the application check to prove the composite foreign key enforces the rule too.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OnboardingDbContext>();
        db.Customers.Add(Customer.Register("+234" + NewPhone()[1..], $"fk{Guid.NewGuid():N}@example.com", "hash", AbiaId, IkejaId, DateTimeOffset.UtcNow));

        var ex = await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));

        ex.InnerException!.Message.ShouldContain("FK_Customers_Lgas_LgaId_StateId");
    }

    [Fact]
    public async Task Database_RejectsDuplicatePhoneNumbers()
    {
        var phone = "+234" + NewPhone()[1..];
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OnboardingDbContext>();
        db.Customers.Add(Customer.Register(phone, $"a{Guid.NewGuid():N}@example.com", "hash", LagosId, IkejaId, DateTimeOffset.UtcNow));
        db.Customers.Add(Customer.Register(phone, $"b{Guid.NewGuid():N}@example.com", "hash", LagosId, IkejaId, DateTimeOffset.UtcNow));

        await Should.ThrowAsync<DuplicateRecordException>(() => ((IUnitOfWork)db).SaveChangesAsync(Ct));
    }
}
