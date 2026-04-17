using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Dapper;
using HusnaPOS.Data;
using HusnaPOS.Models; 

namespace HusnaPOS.Services
{
    public class CustomerService
    {
        private readonly DbConnectionFactory _db;
        public CustomerService(DbConnectionFactory db) => _db = db;

        public async Task<IEnumerable<Customer>> GetAllAsync()
        {
            using var conn = _db.CreateConnection();
            return await conn.QueryAsync<Customer>("SELECT * FROM customer WHERE is_active = 1 ORDER BY customername");
        }

        public async Task<int> AddAsync(Customer c)
        {
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("INSERT INTO customer(customername, customerphone, customeraddress) VALUES(@CustomerName, @CustomerPhone, @CustomerAddress)", c);
            return await conn.QuerySingleAsync<int>("SELECT LAST_INSERT_ID();");
        }

        public async Task UpdateAsync(Customer c)
        {
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("UPDATE customer SET customername=@CustomerName, customerphone=@CustomerPhone, customeraddress=@CustomerAddress WHERE customerid=@CustomerId", c);
        }

        public async Task DeleteAsync(int id)
        {
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("UPDATE customer SET is_active = 0 WHERE customerid = @id", new { id });
        }

        // Logic for balances and history placeholders (Update SQL according to your actual table schema)
        public async Task<decimal> GetOutstandingBalanceAsync(int id) => 0; // Update with actual query
        public async Task<IEnumerable<dynamic>> GetPaymentHistoryAsync(int id) => new List<dynamic>();
        public async Task RecordPaymentAsync(int id, decimal amt, string method, string note) { }
    }
}
