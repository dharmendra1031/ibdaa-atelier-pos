using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

internal static class FreshSqlConnection
{
    // The database and service accounts come from trusted application configuration.
    // Actual least-privilege authorization remains enforced by SQL grants and procedures.
    internal static SqlConnectionStringBuilder Validate(string connectionString)
    {
        var cs = new SqlConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(cs.DataSource) ||
            string.IsNullOrWhiteSpace(cs.InitialCatalog) ||
            new[] { "master", "model", "msdb", "tempdb" }.Contains(cs.InitialCatalog, StringComparer.OrdinalIgnoreCase) ||
            cs.IntegratedSecurity || string.IsNullOrWhiteSpace(cs.UserID) ||
            string.Equals(cs.UserID.Trim(), "sa", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("An explicit application database and restricted SQL service account are required.");
        return cs;
    }

    internal static void ValidateSameDatabase(params string[] connections)
    {
        var settings = connections.Select(Validate).ToArray();
        var first = settings[0];
        if (settings.Any(cs =>
            !string.Equals(cs.DataSource, first.DataSource, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(cs.InitialCatalog, first.InitialCatalog, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("All IBDAA service connections must target the same database.");
        if (settings.Select(cs => cs.UserID.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != settings.Length)
            throw new InvalidOperationException("IBDAA service connections require separate restricted SQL accounts.");
    }
}
