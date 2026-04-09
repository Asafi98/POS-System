using HusnaPOS.Data;
using Dapper;

namespace HusnaPOS.Services;

public class AuthService
{
    private readonly DbConnectionFactory _db;

    public bool IsLoggedIn    { get; private set; } = false;
    public string LoggedInUser { get; private set; } = "";
    public string LoggedInRole { get; private set; } = "";
    public int?   LoggedInUserId { get; private set; }
    public int?   LoggedInOutletId { get; private set; }

    // Allowed pages for this session (empty = all allowed)
    public HashSet<string> AllowedPages { get; private set; } = new();

    public event Action? OnAuthChanged;

    public AuthService(DbConnectionFactory db) => _db = db;

    public async Task<bool> LoginAsync(string username, string password)
    {
        using var conn = _db.CreateConnection();
        var user = await conn.QueryFirstOrDefaultAsync<dynamic>(@"
            SELECT u.user_id, u.username, u.outlet_id, r.role_name,
                   ISNULL(r.allowed_pages, '') AS allowed_pages
            FROM [user] u
            LEFT JOIN user_roles r ON u.role_id = r.role_id
            WHERE u.username = @u AND u.password = @p AND u.is_active = 1",
            new { u = username, p = password });

        if (user != null)
        {
            IsLoggedIn     = true;
            LoggedInUser   = (string)(user.username ?? username);
            LoggedInRole   = (string)(user.role_name ?? "User");
            LoggedInUserId = (int?)user.user_id;
            LoggedInOutletId = (int?)user.outlet_id;

            // Parse allowed pages (comma-separated routes stored in DB)
            string pages = (string)(user.allowed_pages ?? "");
            AllowedPages = string.IsNullOrWhiteSpace(pages)
                ? new HashSet<string>()
                : new HashSet<string>(pages.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()));

            // Admin always has all pages
            if (LoggedInRole == "Admin")
                AllowedPages = new HashSet<string>(); // empty = all

            OnAuthChanged?.Invoke();
            return true;
        }
        return false;
    }

    public bool CanAccess(string route)
    {
        if (!IsLoggedIn) return false;
        if (LoggedInRole == "Admin") return true;
        if (!AllowedPages.Any()) return true; // no restrictions set
        return AllowedPages.Contains(route);
    }

    public void Logout()
    {
        IsLoggedIn     = false;
        LoggedInUser   = "";
        LoggedInRole   = "";
        LoggedInUserId = null;
        AllowedPages   = new();
        OnAuthChanged?.Invoke();
    }
}
