using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Procurement.Api.Security;

internal static class DevelopmentAccountStamp
{
    public const string ClaimType = "developmentAccountStamp";
    public static string? Read(IConfigurationSection account)
    {
        var password = account["Password"];
        if (string.IsNullOrEmpty(password)) return null;
        return Create(account.Path, password, account.GetSection("Roles").Get<string[]>() ?? [], account.GetSection("LegalEntities").Get<string[]>() ?? [], account.GetSection("Warehouses").Get<string[]>() ?? []);
    }
    public static string Create(string path, string password, string[] roles, string[] legalEntities, string[] warehouses)
    {
        static string[] Values(string[] values) => values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var data = JsonSerializer.Serialize(new { stampVersion = 2, path, password, roles = Values(roles), legalEntities = Values(legalEntities), warehouses = Values(warehouses) });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data)));
    }
}
