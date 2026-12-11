using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using TransitDesk.Domain;

namespace TransitDesk.Data;

public static partial class InitializeDesk
{
    public static async Task RunAsync(SqlSettings sql, string adminPassword, string staffEmail,
        string staffPassword, DeskStore store, bool demo)
    {
        ValidateIdentifier(sql.Database);
        ValidateIdentifier(sql.Username);
        var email = CaseRules.NormalizeEmail(staffEmail);
        if (staffPassword.Length is < 14 or > 128 || sql.Password.Length is < 14 or > 128)
            throw new InvalidOperationException("Staff and SQL passwords must contain 14–128 characters.");

        await using var master = new SqlConnection(sql.ConnectionString("master", "sa", adminPassword));
        await master.OpenAsync();
        await using (var create = DeskStore.Command(master, $"""
            IF DB_ID(N'{sql.Database}') IS NULL CREATE DATABASE [{sql.Database}];
            IF SUSER_ID(N'{sql.Username}') IS NULL
            BEGIN
                DECLARE @statement nvarchar(max) = N'CREATE LOGIN [{sql.Username}] WITH PASSWORD = '
                    + QUOTENAME(@password, '''') + N', CHECK_POLICY = ON, CHECK_EXPIRATION = OFF';
                EXEC sys.sp_executesql @statement;
            END;
            """, DeskStore.Text("@password", sql.Password, 128)))
        {
            create.CommandTimeout = 60;
            await create.ExecuteNonQueryAsync();
        }

        await using var database = new SqlConnection(sql.ConnectionString(username: "sa", password: adminPassword));
        await database.OpenAsync();
        var assembly = typeof(InitializeDesk).Assembly;
        using var resource = assembly.GetManifestResourceStream("TransitDesk.Data.Schema.sql") ??
            throw new InvalidOperationException("Schema resource is missing.");
        using var source = new StreamReader(resource);
        await using (var schema = DeskStore.Command(database, await source.ReadToEndAsync()))
            await schema.ExecuteNonQueryAsync();

        var passwordHash = new PasswordHasher<string>().HashPassword(email, staffPassword);
        await using (var grants = DeskStore.Command(database, $"""
            IF DATABASE_PRINCIPAL_ID(N'{sql.Username}') IS NULL CREATE USER [{sql.Username}] FOR LOGIN [{sql.Username}];
            GRANT SELECT ON dbo.StaffAccounts TO [{sql.Username}];
            GRANT SELECT, INSERT, UPDATE ON dbo.FoundItems TO [{sql.Username}];
            GRANT SELECT, INSERT, UPDATE ON dbo.LostReports TO [{sql.Username}];
            GRANT SELECT, INSERT ON dbo.ClaimDecisions TO [{sql.Username}];
            IF NOT EXISTS (SELECT 1 FROM dbo.StaffAccounts WHERE Email = @email)
                INSERT INTO dbo.StaffAccounts (Email, PasswordHash) VALUES (@email, @hash);
            """, DeskStore.Text("@email", email, 254), DeskStore.Text("@hash", passwordHash, 500)))
            await grants.ExecuteNonQueryAsync();

        if (demo) await SeedDemoAsync(store);
    }

    private static async Task SeedDemoAsync(DeskStore store)
    {
        var day = CaseRules.Today;
        FoundSubmission[] examples =
        [
            new("bag", "kadikoy", day, "Canvas commuter bag with a small stitched moon on the inside pocket."),
            new("electronics", "uskudar", day.AddDays(-1), "Wireless headphones with an ivory case and a blue paper label."),
            new("clothing", "yenikapi", day.AddDays(-1), "Light rain jacket with a patch in the inside of the cuff."),
            new("keys", "sogutlucesme", day.AddDays(-2), "Three keys with a small wooden triangle on the ring."),
            new("other", "bakirkoy", day.AddDays(-3), "Reusable bottle with two silver stars beneath the lid."),
            new("bag", "uskudar", day.AddDays(-4), "Soft overnight bag with a rust-colored lining.")
        ];
        for (var index = 0; index < examples.Length; index++)
            await store.SaveItemAsync(examples[index], $"example-{index + 1}");

        TrackingCode.TryHash("7FCF72B8845AC32A5729BDBFAECA2F3C", out var hash);
        await store.SaveReportAsync(hash, new ReportSubmission("bag", "kadikoy", day,
            "traveler@example.test", "Fictional example. A stitched moon is visible inside the pocket."));
    }

    private static void ValidateIdentifier(string name)
    {
        if (!Identifier().IsMatch(name)) throw new InvalidOperationException("Use a simple SQL database and account name.");
    }

    [GeneratedRegex("^[a-zA-Z][a-zA-Z0-9_]{0,39}$", RegexOptions.CultureInvariant)]
    private static partial Regex Identifier();
}
