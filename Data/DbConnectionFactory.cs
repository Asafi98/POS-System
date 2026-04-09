using Microsoft.Data.SqlClient;

namespace HusnaPOS.Data;

public class DbConnectionFactory
{
    private readonly string _connectionString;

    public DbConnectionFactory(IConfiguration config)
    {
        _connectionString = config.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found in appsettings.json.");
    }

    public SqlConnection CreateConnection() => new SqlConnection(_connectionString);
}
