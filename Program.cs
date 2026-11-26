using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Ticketera.Components;
using Ticketera.Components.Account;
using Ticketera.Data;
using Ticketera.Services;

var builder = WebApplication.CreateBuilder(args);
var httpPreview = builder.Environment.IsDevelopment() && builder.Configuration.GetValue<bool>("Preview:Http");
builder.Services.AddRazorComponents().AddInteractiveServerComponents(o => { o.DetailedErrors = false; o.MaxBufferedUnacknowledgedRenderBatches = 5; }).AddHubOptions(o => o.MaximumReceiveMessageSize = 64 * 1024);
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddHttpContextAccessor();
builder.Services.AddLocalization();
var protection = builder.Services.AddDataProtection().SetApplicationName("Ticketera");
if (builder.Configuration["Security:DataProtectionPath"] is { Length: > 0 } keysPath)
    protection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
builder.Services.Configure<ForwardedHeadersOptions>(o => {
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    if (builder.Configuration["ReverseProxy:KnownProxy"] is { Length: > 0 } proxy)
        o.KnownProxies.Add(System.Net.IPAddress.Parse(proxy));
});
builder.Services.AddScoped<IdentityRedirectManager>();
builder.Services.AddScoped<AuthenticationStateProvider, IdentityRevalidatingAuthenticationStateProvider>();
builder.Services.AddScoped<PortalService>();
builder.Services.AddAuthentication(o => { o.DefaultScheme = IdentityConstants.ApplicationScheme; o.DefaultSignInScheme = IdentityConstants.ExternalScheme; }).AddIdentityCookies();
var connection = builder.Configuration.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Configura ConnectionStrings:DefaultConnection mediante user-secrets o variables de entorno.");
if (!builder.Environment.IsDevelopment() && new Npgsql.NpgsqlConnectionStringBuilder(connection).SslMode != Npgsql.SslMode.VerifyFull)
    throw new InvalidOperationException("Producción requiere PostgreSQL con SSL Mode=VerifyFull y un certificado válido.");
builder.Services.AddDbContextFactory<ApplicationDbContext>(o => o.UseNpgsql(connection));
builder.Services.AddIdentityCore<ApplicationUser>(o => {
    o.SignIn.RequireConfirmedAccount = true;
    o.User.RequireUniqueEmail = true;
    o.Password.RequiredLength = 10;
    o.Password.RequiredUniqueChars = 5;
    o.Lockout.MaxFailedAccessAttempts = 5;
    o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    o.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
}).AddRoles<IdentityRole>().AddEntityFrameworkStores<ApplicationDbContext>().AddSignInManager().AddDefaultTokenProviders();
builder.Services.ConfigureApplicationCookie(o => {
    o.Cookie.Name = "Ticketera.Session";
    o.Cookie.HttpOnly = true;
    o.Cookie.SecurePolicy = httpPreview ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.ExpireTimeSpan = TimeSpan.FromHours(8);
    o.SlidingExpiration = true;
    o.LoginPath = "/Account/Login";
    o.AccessDeniedPath = "/Account/AccessDenied";
});
builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(1));
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(o => {
    o.RejectionStatusCode = 429;
    o.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions { PermitLimit = 15, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
var app = builder.Build();
app.UseForwardedHeaders();
app.UseRequestLocalization("es-CL");
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseExceptionHandler("/Error", createScopeForErrors: true);
if (!httpPreview) app.UseHttpsRedirection();
app.Use(async (context, next) => {
    var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    context.Items["CspNonce"] = nonce;
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    context.Response.Headers["Content-Security-Policy"] = $"default-src 'self'; script-src 'self' 'nonce-{nonce}'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self'; connect-src 'self' wss:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    await next();
});
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.Use(async (context, next) => {
    // La restricción de cuenta se aplica a rutas protegidas, no a los recursos
    // públicos de la interfaz: CSS y logos deben cargar también en el primer ingreso.
    if (context.User.Identity?.IsAuthenticated == true
        && context.GetEndpoint()?.Metadata.GetMetadata<IAuthorizeData>() is not null
        && !context.Request.Path.StartsWithSegments("/_blazor")
        && !context.Request.Path.StartsWithSegments("/_framework")
        && !context.Request.Path.StartsWithSegments("/Account")) {
        var manager = context.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await manager.GetUserAsync(context.User);
        if (user is null || !user.IsActive) { await context.RequestServices.GetRequiredService<SignInManager<ApplicationUser>>().SignOutAsync(); context.Response.Redirect("/Account/Login"); return; }
        if (user.MustChangePassword) { context.Response.Redirect("/Account/ChangePassword"); return; }
    }
    await next();
});
app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.MapAdditionalIdentityEndpoints();
app.MapGet("/companies/{id:int}/logo", async (int id, PortalService portal, HttpContext context) => {
    context.Response.Headers.CacheControl = "private, no-store";
    try { var bytes = await portal.LogoAsync(id); return bytes is null ? Results.NotFound() : Results.File(bytes, "image/png"); }
    catch (PortalException) { return Results.Forbid(); }
}).RequireAuthorization();
if (builder.Configuration.GetValue<bool>("Database:AutoMigrate")) {
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.MigrateAsync();
    await Bootstrap.InitializeAsync(scope.ServiceProvider, builder.Configuration);
}
if (args.Contains("--initialize")) {
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.MigrateAsync();
    await Bootstrap.InitializeAsync(scope.ServiceProvider, builder.Configuration);
    return;
}
app.Run();
public partial class Program;
