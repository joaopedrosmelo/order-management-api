using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace OrderManagement.Api.Infrastructure;

public sealed class ApiKeyAuthenticationOptions : AuthenticationSchemeOptions
{
    public const string Scheme = "ApiKey";
    public const string HeaderName = "X-Api-Key";
    public const string ConfigurationSection = "Authentication:ApiKeys";

    /// <summary>Accepted keys. Provide them via configuration/secrets, never hard-coded.</summary>
    public IList<string> ApiKeys { get; } = [];
}

/// <summary>
/// Authenticates calling applications with a shared API key sent in the X-Api-Key header.
/// Keys are compared in constant time to avoid timing attacks.
/// </summary>
public sealed class ApiKeyAuthenticationHandler(
    IOptionsMonitor<ApiKeyAuthenticationOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<ApiKeyAuthenticationOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(ApiKeyAuthenticationOptions.HeaderName, out var provided) ||
            string.IsNullOrWhiteSpace(provided))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var providedBytes = Encoding.UTF8.GetBytes(provided.ToString());
        var index = Options.ApiKeys
            .Select((key, i) => (key, i))
            .Where(k => !string.IsNullOrEmpty(k.key))
            .FirstOrDefault(k => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(k.key), providedBytes));

        if (index.key is null)
        {
            return Task.FromResult(AuthenticateResult.Fail("Invalid API key."));
        }

        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, $"api-client-{index.i}")],
            ApiKeyAuthenticationOptions.Scheme);
        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), ApiKeyAuthenticationOptions.Scheme)));
    }
}
