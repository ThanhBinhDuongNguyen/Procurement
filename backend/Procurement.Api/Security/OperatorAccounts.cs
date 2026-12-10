using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

namespace Procurement.Api.Security;

public sealed class OperatorAccounts
{
    private const string VersionClaim = "operator_account_version";
    private static readonly HashSet<string> AllowedRoles = ["Admin", "Requester", "Buyer", "Approver", "WarehouseQc", "Ap"];
    private readonly PasswordHasher<Account> hasher = new();
    private readonly Dictionary<string, Account> accounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Account dummy = new();

    public OperatorAccounts(IConfiguration configuration)
    {
        foreach (var account in configuration.GetSection("OperatorAccounts").Get<Account[]>() ?? [])
        {
            if (string.IsNullOrWhiteSpace(account.Username) || account.Username.Length > 64 ||
                account.PasswordHash.Length == 0 || account.Roles.Length == 0 ||
                account.Roles.Any(role => !AllowedRoles.Contains(role)) ||
                string.IsNullOrWhiteSpace(account.LegalEntity) || string.IsNullOrWhiteSpace(account.Warehouse) ||
                !accounts.TryAdd(account.Username, account))
                throw new InvalidOperationException("Invalid or duplicate operator account configuration.");
        }

        dummy.PasswordHash = hasher.HashPassword(dummy, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
    }

    public ClaimsPrincipal? Authenticate(string username, string password)
    {
        if (string.IsNullOrWhiteSpace(username) || password.Length is < 1 or > 128) return null;
        var account = accounts.GetValueOrDefault(username.Trim());
        var candidate = account ?? dummy;
        try
        {
            if (hasher.VerifyHashedPassword(candidate, candidate.PasswordHash, password) == PasswordVerificationResult.Failed || account is null)
                return null;
        }
        catch (FormatException)
        {
            return null;
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, account.Username),
            new(ClaimTypes.Name, account.Username),
            new(VersionClaim, Version(account)),
            new("legalEntity", account.LegalEntity),
            new("warehouse", account.Warehouse),
        };
        claims.AddRange(account.Roles.Select(role => new Claim(ClaimTypes.Role, role)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
    }

    public bool IsCurrent(ClaimsPrincipal? principal) =>
        principal?.Identity?.Name is { } name && accounts.TryGetValue(name, out var account) &&
        principal.FindFirstValue(VersionClaim) == Version(account);

    public bool HasOperatorSession(ClaimsPrincipal? principal) => principal?.HasClaim(claim => claim.Type == VersionClaim) == true;

    private static string Version(Account account) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(account)));

    internal sealed class Account
    {
        public Account() { }

        public string Username { get; set; } = "";
        public string PasswordHash { get; set; } = "";
        public string[] Roles { get; set; } = [];
        public string LegalEntity { get; set; } = "";
        public string Warehouse { get; set; } = "";
    }
}
