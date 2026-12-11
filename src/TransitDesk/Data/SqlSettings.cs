using Microsoft.Data.SqlClient;

namespace TransitDesk.Data;

public sealed record SqlSettings(string Server, string Database, string Username, string Password, bool TrustCertificate)
{
    public string ConnectionString(string? database = null, string? username = null, string? password = null) =>
        new SqlConnectionStringBuilder
        {
            DataSource = Server,
            InitialCatalog = database ?? Database,
            UserID = username ?? Username,
            Password = password ?? Password,
            Encrypt = SqlConnectionEncryptOption.Mandatory,
            TrustServerCertificate = TrustCertificate,
            ConnectTimeout = 6,
            ApplicationName = "TransitDesk"
        }.ConnectionString;

    public static SqlSettings Load(IConfiguration configuration) => new(
        configuration["TRANSIT_SQL_SERVER"] ?? "localhost",
        configuration["TRANSIT_SQL_DATABASE"] ?? "TransitDesk",
        configuration["TRANSIT_SQL_USER"] ?? "transit_web",
        configuration["TRANSIT_SQL_PASSWORD"] ?? throw new InvalidOperationException("Set TRANSIT_SQL_PASSWORD."),
        configuration.GetValue<bool>("TRANSIT_SQL_TRUST_CERTIFICATE"));
}
