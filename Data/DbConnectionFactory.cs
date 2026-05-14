/*using MySqlConnector;

namespace HusnaPOS.Data;

public class DbConnectionFactory
{
    private readonly string _connectionString;

    public DbConnectionFactory(IConfiguration config)
    {
        _connectionString = config.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
    }

    public MySqlConnection CreateConnection() => new MySqlConnection(_connectionString);
}
*/
using MySqlConnector;
using HusnaPOS.Services;

namespace HusnaPOS.Data;

/// <summary>
/// Creates a MySQL connection pointed at the correct branch database,
/// based on which branch the current user selected at login.
/// Registered as Scoped so each Blazor circuit (user session) gets its own instance.
/// </summary>
public class DbConnectionFactory
{
    private readonly IConfiguration _config;
    private readonly AuthService    _auth;

    public DbConnectionFactory(IConfiguration config, AuthService auth)
    {
        _config = config;
        _auth   = auth;
    }

    public MySqlConnection CreateConnection()
    {
        // Route to the correct database based on the branch chosen at login.
        // "newbranch" → pos_newbranch DB   |   anything else → pos_malir DB
        var key = _auth.SelectedBranch == "newbranch"
            ? "NewBranchConnection"
            : "MalirConnection";

        var connStr = _config.GetConnectionString(key)
            ?? throw new InvalidOperationException($"Connection string '{key}' not found in appsettings.");

        return new MySqlConnection(connStr);
    }
}
