using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using HusnaPOS.Data; 

namespace HusnaPOS.Services
{
    public class AuthService
    {
        private readonly DbConnectionFactory _db;
        public bool IsLoggedIn { get; private set; }
        public string? LoggedInUser { get; private set; }
        public string? LoggedInRole { get; private set; }
        public int? LoggedInUserId { get; private set; }
        public int? LoggedInOutletId { get; private set; }
        public HashSet<string> AllowedPages { get; private set; } = new();
        public event Action? OnAuthChanged;

        public AuthService(DbConnectionFactory db) => _db = db;

        public async Task<bool> LoginAsync(string username, string password)
        {
            using var conn = _db.CreateConnection();
            var user = await conn.QueryFirstOrDefaultAsync<dynamic>(@"
                SELECT u.user_id, u.username, u.outlet_id, r.role_name, IFNULL(r.allowed_pages, '') AS allowed_pages
                FROM `user` u
                LEFT JOIN user_roles r ON u.role_id = r.role_id
                WHERE u.username = @u AND u.password = @p AND u.is_active = 1",
                new { u = username, p = password });

            if (user != null)
            {
                IsLoggedIn = true;
                LoggedInUser = (string)user.username;
                LoggedInRole = (string)user.role_name;
                LoggedInUserId = (int?)user.user_id;
                LoggedInOutletId = (int?)user.outlet_id;
                string pages = (string)user.allowed_pages;
                AllowedPages = string.IsNullOrWhiteSpace(pages) ? new() : new(pages.Split(',').Select(p => p.Trim()));
                OnAuthChanged?.Invoke();
                return true;
            }
            return false;
        }

        public void Logout()
        {
            IsLoggedIn = false;
            LoggedInUser = null;
            AllowedPages.Clear();
            OnAuthChanged?.Invoke();
        }

        public bool CanAccess(string page) => LoggedInRole == "Admin" || AllowedPages.Contains(page);
    }
}
