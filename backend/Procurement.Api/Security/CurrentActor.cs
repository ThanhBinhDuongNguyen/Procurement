using System.Security.Claims;
using Procurement.Application;

namespace Procurement.Api.Security;

public sealed class CurrentActor(IHttpContextAccessor accessor) : ICurrentActor
{
    private ClaimsPrincipal Principal => accessor.HttpContext?.User ?? new ClaimsPrincipal();
    public string UserId => Principal.Identity?.Name ?? string.Empty;
    public IReadOnlySet<string> Roles => Principal.FindAll(ClaimTypes.Role).Select(x => x.Value).ToHashSet(StringComparer.Ordinal);
    public IReadOnlySet<string> LegalEntities => Principal.FindAll("legalEntity").Select(x => x.Value).ToHashSet(StringComparer.Ordinal);
    public IReadOnlySet<string> Warehouses => Principal.FindAll("warehouse").Select(x => x.Value).ToHashSet(StringComparer.Ordinal);
    public void RequireRole(params string[] roles) { if (!roles.Any(Roles.Contains)) throw new UnauthorizedAccessException("Không có quyền thực hiện thao tác này."); }
    public void RequireLegalEntity(string legalEntityId) { if (!LegalEntities.Contains(legalEntityId)) throw new UnauthorizedAccessException("Không có quyền truy cập pháp nhân này."); }
}
