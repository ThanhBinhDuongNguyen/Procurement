using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Procurement.Api.Security;
using Procurement.Application;
using Procurement.Infrastructure;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("sign-in", context => System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
});
builder.Services.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(options => options.JsonSerializerOptions.MaxDepth = 32);
builder.Services.AddDataProtection().SetApplicationName("Commerce.Procurement")
    .PersistKeysToFileSystem(Directory.CreateDirectory(builder.Configuration["DataProtection:Path"] ?? Path.Combine(builder.Environment.ContentRootPath, ".data", "keys")));
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<Procurement.Api.ContractSchemas>();
builder.Services.AddAuthentication().AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, IntegrationAuthenticationHandler>(IntegrationAuthenticationHandler.SchemeName, _ => { });
builder.Services.AddHttpClient("contracts", client => client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddHostedService<Procurement.Api.OutboxWorker>();
builder.Services.AddScoped<ICurrentActor, CurrentActor>();
builder.Services.AddSingleton(new OperatorAccounts(builder.Configuration));
builder.Services.AddDbContext<ProcurementDbContext>(options => options.UseSqlite(builder.Configuration.GetConnectionString("ProcurementDb") ?? "Data Source=procurement.db"));
var secureCookies = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
builder.Services.AddAntiforgery(options => { options.HeaderName = "X-CSRF-TOKEN"; options.Cookie.Name = "procurement.csrf"; options.Cookie.SecurePolicy = secureCookies; });
builder.Services.AddScoped<CsrfFilter>();
builder.Services.AddScoped<IdempotencyFilter>();
builder.Services.AddControllers(options => { options.Filters.AddService<CsrfFilter>(); options.Filters.AddService<IdempotencyFilter>(); options.Filters.Add<RestProblemFilter>(); }).AddJsonOptions(options => { options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()); options.JsonSerializerOptions.Converters.Add(new Procurement.Api.DecimalStringConverter()); options.JsonSerializerOptions.Converters.Add(new Procurement.Api.MinorAmountStringConverter()); });
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddProblemDetails(); builder.Services.AddEndpointsApiExplorer(); builder.Services.AddSwaggerGen();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = "procurement.session"; options.Cookie.HttpOnly = true; options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = secureCookies;
    options.ExpireTimeSpan = TimeSpan.FromHours(4);
    options.SlidingExpiration = false;
    options.Events.OnRedirectToLogin = context => { context.Response.StatusCode = 401; return Task.CompletedTask; };
    options.Events.OnRedirectToAccessDenied = context => { context.Response.StatusCode = 403; return Task.CompletedTask; };
    options.Events.OnValidatePrincipal = async context =>
    {
        var services = context.HttpContext.RequestServices;
        var operators = services.GetRequiredService<OperatorAccounts>();
        if (operators.IsCurrent(context.Principal)) return;
        var userId = context.Principal?.Identity?.Name;
        var account = services.GetRequiredService<IConfiguration>().GetSection($"DevelopmentAccounts:{userId}");
        var current = DevelopmentAccountStamp.Read(account);
        if (!services.GetRequiredService<IWebHostEnvironment>().IsDevelopment() || string.IsNullOrEmpty(userId) || current is null || current != context.Principal?.FindFirst(DevelopmentAccountStamp.ClaimType)?.Value)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }
    };
});
builder.Services.AddAuthorization(options => options.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
var frontendOrigin = builder.Configuration["FrontendOrigin"];
var corsOrigins = frontendOrigin is { Length: > 0 } ? new[] { frontendOrigin }
    : builder.Environment.IsDevelopment() ? ["http://localhost:3211"] : Array.Empty<string>();
builder.Services.AddCors(options => options.AddPolicy("frontend", policy => policy.WithOrigins(corsOrigins).AllowCredentials().AllowAnyHeader().AllowAnyMethod()));
builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
    options.Limits.MaxRequestBodySize = 10_000_000;
});
var app = builder.Build();
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        if (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/internal"))
            context.Response.Headers.CacheControl = "no-store";
        return Task.CompletedTask;
    });
    await next();
});
app.UseRouting();
app.UseRateLimiter();
app.UseExceptionHandler();
app.UseStatusCodePages(async context =>
{
    var response = context.HttpContext.Response;
    if (!context.HttpContext.Request.Path.StartsWithSegments("/api")) return;
    var code = RestProblemFilter.Code(response.StatusCode);
    var problem = new Microsoft.AspNetCore.Mvc.ProblemDetails { Status = response.StatusCode, Title = code };
    problem.Extensions["code"] = code; problem.Extensions["correlationId"] = context.HttpContext.TraceIdentifier;
    await response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json");
});
if (app.Environment.IsDevelopment()) { app.UseSwagger(); app.UseSwaggerUI(); }
app.UseCors("frontend"); app.UseAuthentication(); app.UseAuthorization(); app.MapControllers();
app.MapGet("/health", async (ProcurementDbContext db, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct) ? Results.Ok(new { status = "ok" }) : Results.StatusCode(503))
    .AllowAnonymous();
using (var scope = app.Services.CreateScope()) { await scope.ServiceProvider.GetRequiredService<ProcurementDbContext>().Database.MigrateAsync(); }
if (app.Environment.IsDevelopment() && builder.Configuration.GetValue<bool>("DemoData:Enabled"))
    using (var demoScope = app.Services.CreateScope()) await UiDemoSeed.InitializeAsync(demoScope.ServiceProvider.GetRequiredService<ProcurementDbContext>());
app.Run();
public partial class Program { }
