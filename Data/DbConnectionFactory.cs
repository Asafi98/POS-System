using MySqlConnector; // This matches the package in your .csproj
using System.Data;

namespace HusnaPOS.Data;

public class DbConnectionFactory
{
    private readonly string _connectionString;

    public DbConnectionFactory(IConfiguration config)
    {
        _connectionString = config.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
    }

    // Changed from SqlConnection to MySqlConnection
    public MySqlConnection CreateConnection() => new MySqlConnection(_connectionString);
}
