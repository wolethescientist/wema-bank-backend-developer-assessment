using System.ComponentModel.DataAnnotations;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Wema.Onboarding.Application.Abstractions;
using Wema.Onboarding.Application.Banks;

namespace Wema.Onboarding.Infrastructure.Banks;

public sealed class AlatApiOptions
{
    public const string SectionName = "AlatApi";

    /// <summary>Gateway base URL of the ALAT tech-test API (must end with '/').</summary>
    [Required]
    [Url]
    public string BaseUrl { get; set; } = "https://wema-alatdev-apimgt.azure-api.net/alat-test/";

    /// <summary>Path of the "Get Banks" operation, relative to <see cref="BaseUrl"/>.</summary>
    [Required]
    public string GetBanksPath { get; set; } = "api/Shared/GetAllBanks";

    /// <summary>
    /// Azure API Management subscription key, sent as <c>Ocp-Apim-Subscription-Key</c> when set.
    /// The portal marks the API as subscription-required, although the endpoint currently answers without one.
    /// </summary>
    public string? SubscriptionKey { get; set; }
}

/// <summary>
/// Typed HttpClient for the ALAT "Get Banks" endpoint. Retries, timeouts and the circuit breaker
/// come from the resilience pipeline configured at registration.
/// </summary>
internal sealed class AlatBankDirectoryClient(HttpClient httpClient, Microsoft.Extensions.Options.IOptions<AlatApiOptions> options)
    : IBankDirectoryClient
{
    private readonly string _getBanksPath = options.Value.GetBanksPath;

    public async Task<IReadOnlyList<BankResponse>> GetBanksAsync(CancellationToken cancellationToken)
    {
        AlatEnvelope? envelope;
        try
        {
            // ResponseHeadersRead + ReadFromJsonAsync deserialises straight from the network stream
            // instead of buffering the whole ~70 KB body as a string first.
            using var response = await httpClient.GetAsync(_getBanksPath, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new BankDirectoryUnavailableException($"Bank directory returned HTTP {(int)response.StatusCode}.");
            }

            envelope = await response.Content.ReadFromJsonAsync(AlatJsonContext.Default.AlatEnvelope, cancellationToken);
        }
        catch (Exception ex) when (ex is not BankDirectoryUnavailableException
                                   && !(ex is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            // Network errors, timeouts, open circuit or malformed JSON. A cancellation requested by the caller passes through unchanged.
            throw new BankDirectoryUnavailableException("Bank directory request failed.", ex);
        }

        if (envelope is null)
        {
            throw new BankDirectoryUnavailableException("Bank directory returned an empty body.");
        }

        if (envelope.HasError || envelope.Result is null)
        {
            var reason = envelope.ErrorMessage ?? string.Join("; ", envelope.ErrorMessages ?? []);
            throw new BankDirectoryUnavailableException($"Bank directory reported an error: {reason}");
        }

        var banks = new List<BankResponse>(envelope.Result.Count);
        foreach (var bank in envelope.Result)
        {
            if (string.IsNullOrWhiteSpace(bank.BankName) || string.IsNullOrWhiteSpace(bank.BankCode))
            {
                continue;
            }

            banks.Add(new BankResponse(
                bank.BankName.Trim(),
                bank.BankCode.Trim(),
                string.IsNullOrWhiteSpace(bank.BankLogo) ? null : bank.BankLogo));
        }

        return banks;
    }
}

/// <summary>Upstream response envelope. The portal documents <c>result</c> as an object, but the live API returns an array.</summary>
internal sealed record AlatEnvelope(
    List<AlatBank>? Result,
    string? ErrorMessage,
    List<string>? ErrorMessages,
    bool HasError,
    string? TimeGenerated);

internal sealed record AlatBank(string? BankName, string? BankCode, string? BankLogo);

/// <summary>Source-generated JSON metadata: no runtime reflection when deserialising the upstream payload.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(AlatEnvelope))]
internal sealed partial class AlatJsonContext : JsonSerializerContext;
