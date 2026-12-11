using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using TransitDesk.Data;
using TransitDesk.Domain;
using Xunit;

namespace TransitDesk.Tests;

public sealed class SqlFixture : IAsyncLifetime
{
    private readonly string suffix = Guid.NewGuid().ToString("N")[..10];
    private string AdminPassword => Environment.GetEnvironmentVariable("TRANSIT_TEST_ADMIN_PASSWORD") ??
        throw new InvalidOperationException("Run the SQL tests through the Compose verify service.");

    public SqlSettings Settings => new(
        Environment.GetEnvironmentVariable("TRANSIT_TEST_SQL") ?? "localhost", $"TransitDeskTest_{suffix}",
        $"transit_test_{suffix}", $"Aa9!{suffix}-{GuidSalt}", true);
    private const string GuidSalt = "local-fixture-password";
    public DeskStore Store { get; private set; } = default!;

    public async Task InitializeAsync()
    {
        Store = new DeskStore(Settings, new EphemeralDataProtectionProvider());
        await InitializeDesk.RunAsync(Settings, AdminPassword, "test-staff@example.test", "Example-Test-Staff-27", Store, false);
    }

    public async Task DisposeAsync()
    {
        SqlConnection.ClearAllPools();
        await using var master = new SqlConnection(Settings.ConnectionString("master", "sa", AdminPassword));
        await master.OpenAsync();
        await using var command = new SqlCommand($"""
            IF DB_ID(N'{Settings.Database}') IS NOT NULL
            BEGIN
                ALTER DATABASE [{Settings.Database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE [{Settings.Database}];
            END;
            IF SUSER_ID(N'{Settings.Username}') IS NOT NULL DROP LOGIN [{Settings.Username}];
            """, master);
        await command.ExecuteNonQueryAsync();
    }
}

public sealed class SqlWorkflowTests(SqlFixture fixture) : IClassFixture<SqlFixture>
{
    private DeskStore Store => fixture.Store;
    private static DateOnly Today => CaseRules.Today;
    private const string Email = "traveler@example.test";
    private const string Evidence = "Fictional owner's handwritten inventory description.";

    [Fact]
    public async Task Public_listing_returns_only_approved_public_fields_and_filters()
    {
        await Store.CheckAsync();
        await Store.SaveItemAsync(new("electronics", "bakirkoy", Today, Evidence));
        var item = Assert.Single(await Store.PublicItemsAsync("electronics", "bakirkoy"));
        Assert.Equal("bakirkoy", item.Station);
        Assert.DoesNotContain(Evidence, System.Text.Json.JsonSerializer.Serialize(item));
        Assert.Empty(await Store.PublicItemsAsync("electronics", "kadikoy"));
    }

    [Fact]
    public async Task Report_is_idempotent_encrypted_and_tracking_exposes_only_state()
    {
        var (id, hash) = await CreateReportAsync("clothing", "bakirkoy");
        await Store.SaveReportAsync(hash, new("clothing", "bakirkoy", Today, Email, "A retry with different input."));
        var report = await Store.ReportAsync(id);
        Assert.NotNull(report);
        Assert.Equal(Email, report.Email);
        Assert.Equal(Evidence, report.Evidence);
        Assert.Single(await Store.ReportsAsync("open"), row => row.Category == "clothing" && row.Station == "bakirkoy");

        await using var connection = new SqlConnection(fixture.Settings.ConnectionString());
        await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT Email, Evidence FROM dbo.LostReports WHERE Id = @id", connection);
        command.Parameters.AddWithValue("@id", id);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.DoesNotContain(Email, reader.GetString(0));
        Assert.DoesNotContain(Evidence, reader.GetString(1));
        Assert.Equal(new TrackedReport("clothing", "open"), await Store.TrackAsync(hash));
        Assert.Null(await Store.TrackAsync(new byte[32]));
    }

    [Fact]
    public async Task Match_rules_and_audit_apply_to_the_same_transaction()
    {
        var (report, hash) = await CreateReportAsync("keys", "uskudar");
        var staffId = await StaffIdAsync();
        await Store.SaveItemAsync(new("keys", "uskudar", Today.AddDays(-1), Evidence));
        await Store.SaveItemAsync(new("keys", "uskudar", Today.AddDays(-5), Evidence));
        await Store.SaveItemAsync(new("keys", "yenikapi", Today, Evidence));
        var match = Assert.Single(await Store.MatchesAsync(report));
        var wrongItem = Assert.Single(await Store.PublicItemsAsync("keys", "yenikapi"));
        Assert.Equal(DecisionOutcome.ItemUnavailable, await Store.DecideAsync(report, wrongItem.Id, staffId, "Wrong station must fail."));
        Assert.Equal("open", (await Store.TrackAsync(hash))?.State);
        Assert.Empty(await Store.HistoryAsync(report));

        Assert.Equal(DecisionOutcome.Recorded, await Store.DecideAsync(report, match.Id, staffId, "Verified the private distinguishing detail."));
        Assert.Equal(DecisionOutcome.ReportUnavailable, await Store.DecideAsync(report, match.Id, staffId, "A later repeat is rejected."));
        Assert.Equal("approved", (await Store.TrackAsync(hash))?.State);
        Assert.Single(await Store.PublicItemsAsync("keys", "uskudar"));
        var audit = Assert.Single(await Store.HistoryAsync(report));
        Assert.Equal("approved", audit.Decision);
        Assert.Equal(match.Id, audit.ItemId);
        Assert.Equal("test-staff@example.test", audit.StaffEmail);
        Assert.Equal("Verified the private distinguishing detail.", audit.Note);
    }

    [Fact]
    public async Task Concurrent_staff_decisions_only_approve_one_claim_for_an_item()
    {
        var (first, _) = await CreateReportAsync("other", "sogutlucesme");
        var (second, _) = await CreateReportAsync("other", "sogutlucesme");
        var staffId = await StaffIdAsync();
        await Store.SaveItemAsync(new("other", "sogutlucesme", Today, Evidence));
        var match = Assert.Single(await Store.MatchesAsync(first));
        var starts = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var competitors = new[] { first, second }.Select(async report =>
        {
            await starts.Task;
            return (Report: report, Result: await Store.DecideAsync(report, match.Id, staffId, "Verified the matching private evidence."));
        }).ToArray();
        starts.SetResult();
        var results = await Task.WhenAll(competitors);
        var winner = Assert.Single(results, result => result.Result == DecisionOutcome.Recorded);
        var loser = Assert.Single(results, result => result.Result == DecisionOutcome.ItemUnavailable);
        Assert.Single(await Store.HistoryAsync(winner.Report));
        Assert.Empty(await Store.HistoryAsync(loser.Report));
        Assert.Equal("open", (await Store.ReportAsync(loser.Report))?.Summary.State);
    }

    [Fact]
    public async Task Unmatched_report_can_close_with_auditable_reason()
    {
        var (id, hash) = await CreateReportAsync("bag", "yenikapi");
        Assert.Equal(DecisionOutcome.Recorded, await Store.DecideAsync(id, null, await StaffIdAsync(), "No identifying evidence matched."));
        Assert.Equal("closed", (await Store.TrackAsync(hash))?.State);
        Assert.Null(Assert.Single(await Store.HistoryAsync(id)).ItemId);
    }

    [Fact]
    public async Task Runtime_account_cannot_change_the_schema_or_overwrite_audit()
    {
        await using var connection = new SqlConnection(fixture.Settings.ConnectionString());
        await connection.OpenAsync();
        await using var create = new SqlCommand("CREATE TABLE dbo.RuntimeMustNotCreate (Id int)", connection);
        await Assert.ThrowsAsync<SqlException>(async () => await create.ExecuteNonQueryAsync());
        await using var update = new SqlCommand("UPDATE dbo.ClaimDecisions SET Note = 'test' WHERE Id = -1", connection);
        await Assert.ThrowsAsync<SqlException>(async () => await update.ExecuteNonQueryAsync());
    }

    private async Task<(int Id, byte[] Hash)> CreateReportAsync(string category, string station)
    {
        TrackingCode.TryHash(TrackingCode.Create(), out var hash);
        await Store.SaveReportAsync(hash, new(category, station, Today, Email, Evidence));
        var row = Assert.IsType<StaffReport>((await Store.ReportsAsync("open"))
            .First(report => report.Category == category && report.Station == station));
        return (row.Id, hash);
    }

    private async Task<int> StaffIdAsync() => (await Store.StaffAsync("test-staff@example.test"))!.Id;
}
