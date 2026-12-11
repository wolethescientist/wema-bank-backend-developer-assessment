using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using Wema.Onboarding.Application.Abstractions;
using Wema.Onboarding.Infrastructure.Banks;

namespace Wema.Onboarding.UnitTests.Infrastructure;

public sealed class AlatBankDirectoryClientTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastRequest = request;
            return Task.FromResult(respond(request));
        }
    }

    private static (AlatBankDirectoryClient Client, StubHandler Handler) Create(HttpStatusCode status, string body)
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        });
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://alat.example/alat-test/") };
        return (new AlatBankDirectoryClient(http, Options.Create(new AlatApiOptions())), handler);
    }

    // Shape copied from the live API (result is an array, plus the undocumented bankLogo field).
    private const string LivePayload = """
        {
          "result": [
            { "bankName": "ALATbyWEMA", "bankCode": "035", "bankLogo": "https://wemaalatblobstorage.blob.core.windows.net/bankimages/035.png" },
            { "bankName": " ACCESS BANK ", "bankCode": "044", "bankLogo": "" },
            { "bankName": "", "bankCode": "999", "bankLogo": null },
            { "bankName": "NO CODE BANK", "bankCode": null }
          ],
          "errorMessage": null,
          "errorMessages": null,
          "hasError": false,
          "timeGenerated": "2026-12-11T14:01:24.6081769Z"
        }
        """;

    [Fact]
    public async Task GetBanks_MapsTheLivePayload_TrimsNames_AndSkipsIncompleteEntries()
    {
        var (client, handler) = Create(HttpStatusCode.OK, LivePayload);

        var banks = await client.GetBanksAsync(TestContext.Current.CancellationToken);

        handler.LastRequest!.RequestUri!.ToString().ShouldBe("https://alat.example/alat-test/api/Shared/GetAllBanks");
        banks.Count.ShouldBe(2);
        banks[0].ShouldBe(new("ALATbyWEMA", "035", "https://wemaalatblobstorage.blob.core.windows.net/bankimages/035.png"));
        banks[1].ShouldBe(new("ACCESS BANK", "044", null));
    }

    [Fact]
    public async Task GetBanks_WhenUpstreamReportsAnError_Throws()
    {
        var (client, _) = Create(HttpStatusCode.OK, """{ "result": null, "errorMessage": "Service down", "hasError": true }""");

        var ex = await Should.ThrowAsync<BankDirectoryUnavailableException>(() => client.GetBanksAsync(TestContext.Current.CancellationToken));

        ex.Message.ShouldContain("Service down");
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task GetBanks_OnNonSuccessStatus_Throws(HttpStatusCode status)
    {
        var (client, _) = Create(status, "{}");

        await Should.ThrowAsync<BankDirectoryUnavailableException>(() => client.GetBanksAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{ "result": { "bankName": "x", "bankCode": "1" }, "hasError": false }""")] // documented (object) shape
    public async Task GetBanks_OnUnexpectedBody_Throws(string body)
    {
        var (client, _) = Create(HttpStatusCode.OK, body);

        await Should.ThrowAsync<BankDirectoryUnavailableException>(() => client.GetBanksAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetBanks_WhenTheCallerCancels_PropagatesCancellation()
    {
        var (client, _) = Create(HttpStatusCode.OK, LivePayload);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => client.GetBanksAsync(cts.Token));
    }
}
