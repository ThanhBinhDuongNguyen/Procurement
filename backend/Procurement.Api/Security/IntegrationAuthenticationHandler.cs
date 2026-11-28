using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Procurement.Api.Security;

public sealed class IntegrationAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, IConfiguration configuration)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "ProcurementIntegration";
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return Task.FromResult(AuthenticateResult.NoResult());
        var supplied = SHA256.HashData(Encoding.UTF8.GetBytes(header[7..]));
        foreach (var connector in configuration.GetSection("IntegrationClients").GetChildren())
        {
            var token = connector["Token"];
            if (string.IsNullOrWhiteSpace(token) || !CryptographicOperations.FixedTimeEquals(supplied, SHA256.HashData(Encoding.UTF8.GetBytes(token)))) continue;
            var source = connector["Source"];
            if (string.IsNullOrWhiteSpace(source)) continue;
            var claims = new List<Claim> { new(ClaimTypes.Name, connector.Key), new(ClaimTypes.Role, "Integration"), new("source", source) };
            if (source == "WMS") claims.Add(new Claim(ClaimTypes.Role, "WarehouseQc"));
            claims.AddRange((connector.GetSection("LegalEntities").Get<string[]>() ?? []).Select(x => new Claim("legalEntity", x)));
            claims.AddRange((connector.GetSection("Warehouses").Get<string[]>() ?? []).Select(x => new Claim("warehouse", x)));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName)), SchemeName)));
        }
        return Task.FromResult(AuthenticateResult.Fail("Invalid connector credential."));
    }
}
