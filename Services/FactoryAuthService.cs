using Dapper;
using HusnaPOS.Data;

namespace HusnaPOS.Services;

public class FactoryAuthService
{
    private readonly DbConnectionFactory _db;

    public bool   IsLoggedIn     { get; private set; }
    public string LoggedInUser   { get; private set; } = "";
    public string FullName       { get; private set; } = "";
    public int?   LoggedInUserId { get; private set; }

    public event Action? OnAuthChanged;

    public FactoryAuthService(DbConnectionFactory db) => _db = db;

    public async Task<bool> LoginAsync(string username, string password)
    {
        using var conn = _db.CreateConnection();
        var user = await conn.QueryFirstOrDefaultAsync<dynamic>(@"
            SELECT factory_user_id, username, password, full_name
            FROM factory_users
            WHERE username = @u AND is_active = 1",
            new { u = username });

        if (user == null) return false;

        string stored = (string)(user.password ?? "");
        bool valid = stored.StartsWith("$2")
            ? BCrypt.Net.BCrypt.Verify(password, stored)
            : stored == password;

        if (!valid) return false;

        IsLoggedIn     = true;
        LoggedInUser   = (string)(user.username ?? username);
        FullName       = (string)(user.full_name ?? LoggedInUser);
        LoggedInUserId = (int?)user.factory_user_id;
        OnAuthChanged?.Invoke();
        return true;
    }

    public void Logout()
    {
        IsLoggedIn     = false;
        LoggedInUser   = "";
        FullName       = "";
        LoggedInUserId = null;
        OnAuthChanged?.Invoke();
    }
}
