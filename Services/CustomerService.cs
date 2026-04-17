using System.Threading.Tasks;
using Dapper;
using HusnaPOS.Models;

namespace HusnaPOS.Services
{
    public class CustomerService
    {
        private readonly DatabaseService _db;
        public CustomerService(DatabaseService db) => _db = db;

        public async Task<int> AddAsync(Customer c)
        {
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync(@"
                INSERT INTO customer(customername, customerphone, customeraddress, customer_email, customer_notes)
                VALUES(@CustomerName, NULLIF(@CustomerPhone, ''), NULLIF(@CustomerAddress, ''), NULLIF(@CustomerEmail, ''), NULLIF(@CustomerNotes, ''))", 
                new { c.CustomerName, CustomerPhone = c.CustomerPhone ?? "", CustomerAddress = c.CustomerAddress ?? "", CustomerEmail = c.CustomerEmail ?? "", CustomerNotes = c.CustomerNotes ?? "" });

            return await conn.QuerySingleAsync<int>("SELECT LAST_INSERT_ID();");
        }
    }
}
