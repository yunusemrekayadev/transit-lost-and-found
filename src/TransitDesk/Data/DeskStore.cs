using System.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using TransitDesk.Domain;

namespace TransitDesk.Data;

public sealed class DeskStore(SqlSettings settings, IDataProtectionProvider protection)
{
    private readonly IDataProtector secrets = protection.CreateProtector("TransitDesk.case-private-fields.v1");

    public async Task CheckAsync()
    {
        await using var connection = await OpenAsync();
        await using var command = Command(connection, "SELECT TOP (0) Id FROM dbo.FoundItems");
        await command.ExecuteNonQueryAsync();
    }

    public Task<PublicItem[]> PublicItemsAsync(string? category = null, string? station = null) => QueryAsync("""
        SELECT TOP (60) Id, Category, Station, FoundOn
        FROM dbo.FoundItems
        WHERE Claimed = 0 AND (@category IS NULL OR Category = @category)
            AND (@station IS NULL OR Station = @station)
        ORDER BY FoundOn DESC, Id DESC
        """, reader => new PublicItem(reader.GetInt32(0), reader.GetString(1), reader.GetString(2), Day(reader, 3)),
        Code("@category", category), Code("@station", station));

    public Task<InventoryItem[]> InventoryAsync() => QueryAsync("""
        SELECT TOP (60) Id, Category, Station, FoundOn, Claimed
        FROM dbo.FoundItems ORDER BY Id DESC
        """, reader => new InventoryItem(reader.GetInt32(0), reader.GetString(1), reader.GetString(2),
            Day(reader, 3), reader.GetBoolean(4)));

    public Task<StaffReport[]> ReportsAsync(string? state) => QueryAsync("""
        SELECT TOP (60) Id, Category, Station, LostOn, State
        FROM dbo.LostReports WHERE @state IS NULL OR State = @state ORDER BY Id DESC
        """, ReadReport, Code("@state", state));

    public async Task<ReportDetails?> ReportAsync(int id) => (await QueryAsync("""
        SELECT Id, Category, Station, LostOn, State, Email, Evidence FROM dbo.LostReports WHERE Id = @id
        """, reader => new ReportDetails(ReadReport(reader), secrets.Unprotect(reader.GetString(5)),
            secrets.Unprotect(reader.GetString(6))), Number("@id", id))).SingleOrDefault();

    public Task<StaffItem[]> MatchesAsync(int reportId) => QueryAsync("""
        SELECT TOP (20) f.Id, f.Category, f.Station, f.FoundOn, f.Evidence
        FROM dbo.FoundItems f JOIN dbo.LostReports r ON r.Id = @id
        WHERE f.Claimed = 0 AND r.State = 'open' AND f.Category = r.Category AND f.Station = r.Station
            AND f.FoundOn BETWEEN DATEADD(day, -3, r.LostOn) AND DATEADD(day, 3, r.LostOn)
        ORDER BY ABS(DATEDIFF(day, r.LostOn, f.FoundOn)), f.Id
        """, ReadItem, Number("@id", reportId));

    public Task<ClaimDecision[]> HistoryAsync(int reportId) => QueryAsync("""
        SELECT d.Decision, d.Note, s.Email, d.FoundItemId, d.RecordedAt
        FROM dbo.ClaimDecisions d JOIN dbo.StaffAccounts s ON s.Id = d.StaffId
        WHERE d.ReportId = @id ORDER BY d.Id DESC
        """, reader => new ClaimDecision(reader.GetString(0), secrets.Unprotect(reader.GetString(1)),
            reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetInt32(3), reader.GetDateTime(4)),
        Number("@id", reportId));

    public async Task<StaffAccount?> StaffAsync(string email) => (await QueryAsync("""
        SELECT Id, Email, PasswordHash FROM dbo.StaffAccounts WHERE Email = @email
        """, reader => new StaffAccount(reader.GetInt32(0), reader.GetString(1), reader.GetString(2)),
        Text("@email", email, 254))).SingleOrDefault();

    public async Task<TrackedReport?> TrackAsync(byte[] hash) => (await QueryAsync("""
        SELECT Category, State FROM dbo.LostReports WHERE TrackingHash = @hash
        """, reader => new TrackedReport(reader.GetString(0), reader.GetString(1)), Hash(hash))).SingleOrDefault();

    public async Task SaveReportAsync(byte[] hash, ReportSubmission input)
    {
        var report = CaseRules.Validate(input, CaseRules.Today);
        try
        {
            await ExecuteAsync("""
                INSERT INTO dbo.LostReports (TrackingHash, Category, Station, LostOn, Email, Evidence)
                VALUES (@hash, @category, @station, @day, @email, @evidence)
                """, Hash(hash), Code("@category", report.Category), Code("@station", report.Station),
                Date("@day", report.LostOn), Text("@email", secrets.Protect(report.Email)),
                Text("@evidence", secrets.Protect(report.Evidence)));
        }
        catch (SqlException error) when (error.Number is 2601 or 2627)
        {
            // A repeated submission carries the same signed request key and returns the same receipt.
        }
    }

    public async Task SaveItemAsync(FoundSubmission input, string? demoKey = null)
    {
        var item = CaseRules.Validate(input, CaseRules.Today);
        await ExecuteAsync("""
            INSERT INTO dbo.FoundItems (Category, Station, FoundOn, Evidence, DemoKey)
            SELECT @category, @station, @day, @evidence, @demoKey
            WHERE @demoKey IS NULL OR NOT EXISTS (SELECT 1 FROM dbo.FoundItems WHERE DemoKey = @demoKey)
            """, Code("@category", item.Category), Code("@station", item.Station), Date("@day", item.FoundOn),
            Text("@evidence", secrets.Protect(item.Evidence)), Code("@demoKey", demoKey, 32));
    }

    public async Task<DecisionOutcome> DecideAsync(int reportId, int? itemId, int staffId, string note)
    {
        var safeNote = CaseRules.RequireText(note, 8, 1200);
        var decision = itemId.HasValue ? "approved" : "closed";
        await using var connection = await OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        await using var report = Command(connection, """
            UPDATE dbo.LostReports SET State = @state WHERE Id = @reportId AND State = 'open'
            """, Code("@state", decision), Number("@reportId", reportId));
        report.Transaction = transaction;
        if (await report.ExecuteNonQueryAsync() != 1)
        {
            await transaction.RollbackAsync();
            return DecisionOutcome.ReportUnavailable;
        }

        if (itemId is int foundId)
        {
            await using var item = Command(connection, """
                UPDATE f SET Claimed = 1 FROM dbo.FoundItems f JOIN dbo.LostReports r ON r.Id = @reportId
                WHERE f.Id = @itemId AND f.Claimed = 0 AND f.Category = r.Category AND f.Station = r.Station
                    AND f.FoundOn BETWEEN DATEADD(day, -3, r.LostOn) AND DATEADD(day, 3, r.LostOn)
                """, Number("@reportId", reportId), Number("@itemId", foundId));
            item.Transaction = transaction;
            if (await item.ExecuteNonQueryAsync() != 1)
            {
                await transaction.RollbackAsync();
                return DecisionOutcome.ItemUnavailable;
            }
        }

        await using var audit = Command(connection, """
            INSERT INTO dbo.ClaimDecisions (ReportId, FoundItemId, StaffId, Decision, Note)
            VALUES (@reportId, @itemId, @staffId, @decision, @note)
            """, Number("@reportId", reportId), Number("@itemId", itemId), Number("@staffId", staffId),
            Code("@decision", decision), Text("@note", secrets.Protect(safeNote)));
        audit.Transaction = transaction;
        await audit.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
        return DecisionOutcome.Recorded;
    }

    private static StaffReport ReadReport(SqlDataReader reader) => new(reader.GetInt32(0),
        reader.GetString(1), reader.GetString(2), Day(reader, 3), reader.GetString(4));

    private StaffItem ReadItem(SqlDataReader reader) => new(reader.GetInt32(0), reader.GetString(1),
        reader.GetString(2), Day(reader, 3), secrets.Unprotect(reader.GetString(4)));

    private static DateOnly Day(SqlDataReader reader, int position) => DateOnly.FromDateTime(reader.GetDateTime(position));

    private async Task<SqlConnection> OpenAsync()
    {
        var connection = new SqlConnection(settings.ConnectionString());
        try
        {
            await connection.OpenAsync();
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private async Task<T[]> QueryAsync<T>(string sql, Func<SqlDataReader, T> read, params SqlParameter[] parameters)
    {
        await using var connection = await OpenAsync();
        await using var command = Command(connection, sql, parameters);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<T>();
        while (await reader.ReadAsync()) rows.Add(read(reader));
        return [.. rows];
    }

    private async Task ExecuteAsync(string sql, params SqlParameter[] parameters)
    {
        await using var connection = await OpenAsync();
        await using var command = Command(connection, sql, parameters);
        await command.ExecuteNonQueryAsync();
    }

    internal static SqlCommand Command(SqlConnection connection, string sql, params SqlParameter[] parameters)
    {
        var command = new SqlCommand(sql, connection) { CommandTimeout = 15 };
        command.Parameters.AddRange(parameters);
        return command;
    }

    internal static SqlParameter Text(string name, string? value, int size = -1) =>
        new(name, SqlDbType.NVarChar, size) { Value = (object?)value ?? DBNull.Value };

    internal static SqlParameter Code(string name, string? value, int size = 24) =>
        new(name, SqlDbType.VarChar, size) { Value = (object?)value ?? DBNull.Value };

    private static SqlParameter Number(string name, int? value) =>
        new(name, SqlDbType.Int) { Value = (object?)value ?? DBNull.Value };

    private static SqlParameter Date(string name, DateOnly value) =>
        new(name, SqlDbType.Date) { Value = value.ToDateTime(TimeOnly.MinValue) };

    private static SqlParameter Hash(byte[] value) => new("@hash", SqlDbType.Binary, 32) { Value = value };
}
