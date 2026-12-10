using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Antiforgery;
using Procurement.Api.Security;

namespace Procurement.Api.Controllers;

[ApiController, Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    [AllowAnonymous, HttpGet("csrf")]
    public IActionResult Csrf([FromServices] IAntiforgery antiforgery) => Ok(new { token = antiforgery.GetAndStoreTokens(HttpContext).RequestToken });

    [AllowAnonymous, HttpPost("login"), Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("sign-in")]
    public async Task<IActionResult> Login(LoginRequest request, [FromServices] OperatorAccounts accounts)
    {
        var principal = accounts.Authenticate(request.UserId, request.Password);
        if (principal is null) return await DevelopmentLoginOrUnauthorized(request);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
        HttpContext.User = principal;
        return Me();
    }

    private Task<IActionResult> DevelopmentLoginOrUnauthorized(LoginRequest request) =>
        HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment()
            ? DevelopmentLogin(request) : Task.FromResult<IActionResult>(Unauthorized());

    [AllowAnonymous, HttpPost("development-login"), Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("sign-in")]
    public async Task<IActionResult> DevelopmentLogin(LoginRequest request)
    {
        if (!HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment()) return NotFound();
        if (string.IsNullOrWhiteSpace(request.UserId) || !System.Text.RegularExpressions.Regex.IsMatch(request.UserId, "^[a-zA-Z0-9._-]{1,64}$")) return Unauthorized();
        var configuration = HttpContext.RequestServices.GetRequiredService<IConfiguration>();
        var account = configuration.GetSection("DevelopmentAccounts").GetChildren().SingleOrDefault(x => string.Equals(x.Key, request.UserId, StringComparison.OrdinalIgnoreCase));
        if (account is null) return Unauthorized();
        var canonicalUserId = account.Key;
        var password = account["Password"];
        if (string.IsNullOrEmpty(password) || request.Password != password) return Unauthorized();
        var roles = account.GetSection("Roles").Get<string[]>() ?? [];
        var scopes = account.GetSection("LegalEntities").Get<string[]>() ?? [];
        var warehouses = account.GetSection("Warehouses").Get<string[]>() ?? [];
        var claims = new List<Claim> { new(ClaimTypes.Name, canonicalUserId), new(DevelopmentAccountStamp.ClaimType, DevelopmentAccountStamp.Create(account.Path, password, roles, scopes, warehouses)) };
        claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));
        claims.AddRange(scopes.Select(scope => new Claim("legalEntity", scope)));
        claims.AddRange(warehouses.Select(warehouse => new Claim("warehouse", warehouse)));
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
        return Ok(new { userId = canonicalUserId, roles, legalEntities = scopes, warehouses });
    }
    [HttpPost("logout")] public async Task<IActionResult> Logout() { await HttpContext.SignOutAsync(); return NoContent(); }
    [HttpGet("me")]
    public IActionResult Me() => Ok(new { userId = User.Identity!.Name, roles = User.FindAll(ClaimTypes.Role).Select(x => x.Value).ToArray(), legalEntities = User.FindAll("legalEntity").Select(x => x.Value).ToArray(), warehouses = User.FindAll("warehouse").Select(x => x.Value).ToArray() });
}
public sealed record LoginRequest(string UserId, string Password);
