using MySqlConnector;
using HusnaPOS.Services;

namespace HusnaPOS.Data;

/// <summary>
/// Creates a MySQL connection pointed at the correct branch database.
/// Depends on BranchContext (NOT AuthService) to avoid a circular dependency:
///   AuthService → DbConnectionFactory → BranchContext   (no cycle)
/// </summary>
public class DbConnectionFactory
{
    private readonly IConfiguration _config;
    private readonly BranchContext  _branch;

    public DbConnectionFactory(IConfiguration config, BranchContext branch)
    {
        _config = config;
        _branch = branch;
    }

    public MySqlConnection CreateConnection()
    {
        var key = _branch.SelectedBranch == "newbranch"
            ? "NewBranchConnection"
            : "MalirConnection";

        var connStr = _config.GetConnectionString(key);
        if (string.IsNullOrWhiteSpace(connStr))
            throw new InvalidOperationException(
                $"Connection string '{key}' is not set. In production, set it via the " +
                $"ConnectionStrings__{key} environment variable (appsettings.json intentionally ships blank).");

        return new MySqlConnection(connStr);
    }
}
