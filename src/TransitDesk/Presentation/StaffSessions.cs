using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using TransitDesk.Data;
using TransitDesk.Domain;

namespace TransitDesk.Presentation;

public sealed record DeskOptions(bool Demo);

public static class StaffSessions
{
    private const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;
    private static readonly PasswordHasher<string> Hasher = new();
    private static readonly string DummyHash = Hasher.HashPassword("unverified", Guid.NewGuid().ToString("N"));

    public static void MapStaffSessions(this WebApplication app)
    {
        var group = app.MapGroup("/{locale:regex(^(en|tr)$)}/session");
        group.MapPost("/sign-in", SignInAsync).RequireRateLimiting("login");
        group.MapPost("/sign-out", async (HttpContext context, string locale, [FromForm] string submit) =>
        {
            await context.SignOutAsync(Scheme);
            return Results.Redirect($"/{locale}");
        }).RequireAuthorization();
    }

    private static async Task<IResult> SignInAsync(HttpContext context, string locale,
        [FromForm] string? email, [FromForm] string? password, [FromForm] string? demo,
        DeskStore store, DeskOptions options)
    {
        StaffAccount? staff = null;
        if (demo == "yes")
        {
            if (!options.Demo) return Results.NotFound();
            staff = await store.StaffAsync("staff@example.test");
        }
        else if (email is { Length: <= 254 } && password is { Length: <= 128 })
        {
            var normalized = email.Trim().ToLowerInvariant();
            var account = await store.StaffAsync(normalized);
            var verified = Hasher.VerifyHashedPassword(normalized, account?.PasswordHash ?? DummyHash, password);
            if (verified != PasswordVerificationResult.Failed) staff = account;
        }

        if (staff is null) return Results.Redirect($"/{locale}/staff/sign-in?invalid=1");

        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, staff.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new Claim(ClaimTypes.Name, staff.Email)
        ], Scheme));
        await context.SignInAsync(Scheme, principal);
        return Results.Redirect($"/{locale}/staff");
    }
}
