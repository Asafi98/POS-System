using System;
using System.Collections.Generic;
using System.Linq;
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

        public async Task<List<Customer>> GetAllAsync()
        {
            using var conn = _db.CreateConnection();
            var result = await conn.QueryAsync<Customer>("SELECT * FROM customer WHERE is_active = 1 ORDER BY customername");
            return result.ToList();
        }

        public async Task<List<Customer>> SearchAsync(string query)
        {
            using var conn = _db.CreateConnection();
            var result = await conn.QueryAsync<Customer>(
                "SELECT * FROM customer WHERE is_active = 1 AND (customername LIKE @q OR customerphone LIKE @q)", 
                new { q = $"%{query}%" });
            return result.ToList();
        }

        public async Task<int> AddAsync(Customer c)
        {
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync(@"
                INSERT INTO customer(customername, customerphone, customeraddress, customer_email, customer_notes)
                VALUES(@CustomerName, @CustomerPhone, @CustomerAddress, @CustomerEmail, @CustomerNotes)", c);
            return await conn.QuerySingleAsync<int>("SELECT LAST_INSERT_ID();");
        }

        public async Task UpdateAsync(Customer c)
        {
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync(@"
                UPDATE customer 
                SET customername=@CustomerName, customerphone=@CustomerPhone, customeraddress=@CustomerAddress 
                WHERE customerid=@CustomerId", c);
        }

        public async Task DeleteAsync(int id)
        {
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("UPDATE customer SET is_active = 0 WHERE customerid = @id", new { id });
        }

        public async Task<decimal> GetOutstandingBalanceAsync(int id)
        {
            using var conn = _db.CreateConnection();
            return await conn.QueryFirstOrDefaultAsync<decimal>(
                "SELECT IFNULL(SUM(total_amount - paid_amount), 0) FROM invoices WHERE customer_id = @id", 
                new { id });
        }

        public async Task<List<CustomerPayment>> GetPaymentHistoryAsync(int id)
        {
            using var conn = _db.CreateConnection();
            var result = await conn.QueryAsync<CustomerPayment>(
                "SELECT * FROM customer_payments WHERE customer_id = @id ORDER BY payment_date DESC", 
                new { id });
            return result.ToList();
        }

        // This version handles the individual parameters
        public async Task RecordPaymentAsync(int id, decimal amt = 0, string method = "Cash", string note = "")
        {
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync(@"
                INSERT INTO customer_payments (customer_id, amount, payment_method, notes, payment_date)
                VALUES (@id, @amt, @method, @note, NOW())", 
                new { id, amt, method, note });
        }

        // This version handles the whole object (fixes Error CS1503)
        public async Task RecordPaymentAsync(CustomerPayment p)
        {
            await RecordPaymentAsync(p.CustomerId, p.Amount, p.PaymentMethod ?? "Cash", p.Notes ?? "");
        }
    }
}
