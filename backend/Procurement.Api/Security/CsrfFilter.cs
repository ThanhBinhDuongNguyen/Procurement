using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Procurement.Api.Security;

public sealed class CsrfFilter(IAntiforgery antiforgery) : IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var method = context.HttpContext.Request.Method;
        if (context.HttpContext.User.Identity is { IsAuthenticated: true, AuthenticationType: IntegrationAuthenticationHandler.SchemeName }) return;
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method)) return;
        try { await antiforgery.ValidateRequestAsync(context.HttpContext); }
        catch (AntiforgeryValidationException)
        {
            var problem = new ProblemDetails { Status = 400, Title = "CSRF_INVALID", Detail = "CSRF token thiếu hoặc không hợp lệ." };
            problem.Extensions["code"] = "CSRF_INVALID";
            problem.Extensions["correlationId"] = context.HttpContext.TraceIdentifier;
            context.Result = new BadRequestObjectResult(problem);
        }
    }
}
