using MySqlConnector; // Correct driver for MySQL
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

    // This now returns a MySQL connection instead of a SQL Server one
    public MySqlConnection CreateConnection() => new MySqlConnection(_connectionString);
}
