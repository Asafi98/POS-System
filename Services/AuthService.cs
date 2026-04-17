using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dapper;

namespace HusnaPOS.Services
{
    public class AuthService
    {
        private readonly DatabaseService _db;

        // Properties needed for your login logic
        public bool IsLoggedIn { get; private set; }
        public string LoggedInUser { get; private set; }
        public string LoggedInRole { get; private set; }
        public int? LoggedInUserId { get; private set; }
        public int? LoggedInOutletId { get; private set; }
        public HashSet<string> AllowedPages { get; private set; } = new HashSet<string>();
        public event Action OnAuthChanged;

        public AuthService(DatabaseService db)
        {
            _db = db;
        }

        public async Task<bool> LoginAsync(string username, string password)
        {
            using var conn = _db.CreateConnection();
            
            // Note: Use `user` with backticks because it is a reserved word in MySQL
            var user = await conn.QueryFirstOrDefaultAsync<dynamic>(@"
                SELECT u.user_id, u.username, u.outlet_id, r.role_name,
                       IFNULL(r.allowed_pages, '') AS allowed_pages
                FROM `user` u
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

                // Parse allowed pages
                string pages = (string)(user.allowed_pages ?? "");
                AllowedPages = string.IsNullOrWhiteSpace(pages)
                    ? new HashSet<string>()
                    : new HashSet<string>(pages.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()));

                // Admin logic
                if (LoggedInRole == "Admin")
                    AllowedPages = new HashSet<string>();

                OnAuthChanged?.Invoke();
                return true;
            }
            return false;
        }
    }
}
