using System;
using System.Threading.Tasks;
using Dapper;
using HusnaPOS.Data;
using HusnaPOS.Models; 

namespace HusnaPOS.Services
{
    public class CustomerService
    {
        private readonly DbConnectionFactory _db;

        public CustomerService(DbConnectionFactory db)
        {
            _db = db;
        }

        public async Task<int> AddAsync(Customer c)
        {
            using var conn = _db.CreateConnection();
            
            await conn.ExecuteAsync(@"
                INSERT INTO customer(customername, customerphone, customeraddress, customer_email, customer_notes)
                VALUES(@CustomerName, 
                       NULLIF(@CustomerPhone, ''), 
                       NULLIF(@CustomerAddress, ''), 
                       NULLIF(@CustomerEmail, ''), 
                       NULLIF(@CustomerNotes, ''))", 
                new
                {
                    c.CustomerName,
                    CustomerPhone   = c.CustomerPhone   ?? string.Empty,
                    CustomerAddress = c.CustomerAddress ?? string.Empty,
                    CustomerEmail   = c.CustomerEmail   ?? string.Empty,
                    CustomerNotes   = c.CustomerNotes   ?? string.Empty
                });

            return await conn.QuerySingleAsync<int>("SELECT LAST_INSERT_ID();");
        }
    }
}
