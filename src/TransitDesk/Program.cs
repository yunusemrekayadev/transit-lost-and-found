using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;
using TransitDesk.Components;
using TransitDesk.Data;
using TransitDesk.Presentation;

if (args.Contains("--healthcheck", StringComparer.Ordinal))
{
    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
    try
    {
        using var response = await client.GetAsync("http://127.0.0.1:8080/healthz");
        return response.IsSuccessStatusCode ? 0 : 1;
    }
    catch (HttpRequestException) { return 1; }
    catch (TaskCanceledException) { return 1; }
}

var builder = WebApplication.CreateBuilder(args.Where(argument => argument != "--setup").ToArray());
var secureCookies = builder.Configuration.GetValue("TRANSIT_SECURE_COOKIES", true);
var demo = builder.Configuration.GetValue<bool>("TRANSIT_DEMO");
builder.Services.AddSingleton(SqlSettings.Load(builder.Configuration));
builder.Services.AddSingleton<DeskStore>();
builder.Services.AddSingleton(new DeskOptions(demo));
builder.Services.AddRazorComponents();
builder.Services.AddCascadingAuthenticationState();
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("TransitDesk")
    .PersistKeysToFileSystem(new DirectoryInfo(builder.Configuration["TRANSIT_KEYS_PATH"] ?? ".keys"));
if (builder.Configuration["TRANSIT_KEY_CERTIFICATE_PATH"] is { Length: > 0 } certificatePath)
{
    var certificate = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12FromFile(
        certificatePath, builder.Configuration["TRANSIT_KEY_CERTIFICATE_PASSWORD"]);
    dataProtection.ProtectKeysWithCertificate(certificate);
}
builder.Services.AddAntiforgery(options =>
{
    options.Cookie.Name = "transit-csrf";
    options.Cookie.SecurePolicy = secureCookies ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = "transit-staff";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = secureCookies ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.Redirect($"/{Copy.FromPath(context.Request.Path.ToString())}/staff/sign-in");
        return Task.CompletedTask;
    };
});
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("intake", context => Bucket(context, 30));
    options.AddPolicy("login", context => Bucket(context, 12));
    options.OnRejected = async (context, cancellation) =>
        await context.HttpContext.Response.WriteAsync(
            Copy.Text(Copy.FromPath(context.HttpContext.Request.Path.ToString()), "limited"), cancellation);
});

var app = builder.Build();
if (args.Contains("--setup", StringComparer.Ordinal))
{
    await InitializeDesk.RunAsync(app.Services.GetRequiredService<SqlSettings>(),
        app.Configuration["TRANSIT_SQL_ADMIN_PASSWORD"] ?? throw new InvalidOperationException("Set the SQL administrator password."),
        app.Configuration["TRANSIT_STAFF_EMAIL"] ?? throw new InvalidOperationException("Set the staff email."),
        app.Configuration["TRANSIT_STAFF_PASSWORD"] ?? throw new InvalidOperationException("Set the staff password."),
        app.Services.GetRequiredService<DeskStore>(), demo);
    return 0;
}

app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    context.Response.ContentType = "text/plain; charset=utf-8";
    await context.Response.WriteAsync(Copy.Text(Copy.FromPath(context.Request.Path.ToString()), "error"));
}));
app.Use(async (context, next) =>
{
    context.Response.Headers["Referrer-Policy"] = "same-origin";
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.XFrameOptions = "DENY";
    if (context.Request.RouteValues.TryGetValue("locale", out var requested) &&
        requested is string language && language is not ("en" or "tr"))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }
    if (context.Request.Path.StartsWithSegments("/en") || context.Request.Path.StartsWithSegments("/tr"))
        context.Response.Headers.CacheControl = "no-store";
    await next();
});
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapGet("/", () => Results.Redirect("/tr"));
app.MapGet("/healthz", async (DeskStore store) =>
{
    try
    {
        await store.CheckAsync();
        return Results.Ok(new { status = "ok" });
    }
    catch (Microsoft.Data.SqlClient.SqlException)
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
});
app.MapStaffSessions();
app.MapRazorComponents<App>();
await app.RunAsync();
return 0;

static RateLimitPartition<string> Bucket(HttpContext context, int limit) =>
    RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = TimeSpan.FromMinutes(1) });
