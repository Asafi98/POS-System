using Dapper;
using HusnaPOS.Data;
using HusnaPOS.Models;

namespace HusnaPOS.Services;

public class CustomerService
{
    private readonly DbConnectionFactory _db;
    public CustomerService(DbConnectionFactory db) => _db = db;

    public async Task<List<Customer>> GetAllAsync()
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<Customer>(@"
            SELECT customerid AS CustomerId, customername AS CustomerName,
                   customerphone AS CustomerPhone, customeraddress AS CustomerAddress,
                   customer_email AS CustomerEmail, customer_notes AS CustomerNotes,
                   is_active AS IsActive, created_at AS CreatedAt
            FROM customer WHERE is_active=1 ORDER BY customername LIMIT 500");
        return r.ToList();
    }

    public async Task<List<Customer>> SearchAsync(string text)
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<Customer>(@"
            SELECT customerid AS CustomerId, customername AS CustomerName,
                   customerphone AS CustomerPhone, customeraddress AS CustomerAddress,
                   customer_email AS CustomerEmail, is_active AS IsActive
            FROM customer
            WHERE is_active=1 AND (customername LIKE @t OR customerphone LIKE @t)
            LIMIT 50",
            new { t = $"%{text}%" });
        return r.ToList();
    }

    public async Task<int> AddAsync(Customer c)
    {
        if (string.IsNullOrWhiteSpace(c.CustomerName))
            throw new ArgumentException("Customer name is required.");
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
        return await conn.QuerySingleAsync<int>("SELECT LAST_INSERT_ID()");
    }

    public async Task UpdateAsync(Customer c)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"
            UPDATE customer
            SET customerphone   = NULLIF(@CustomerPhone, ''),
                customeraddress = NULLIF(@CustomerAddress, ''),
                customer_email  = NULLIF(@CustomerEmail, ''),
                customer_notes  = NULLIF(@CustomerNotes, '')
            WHERE customerid=@CustomerId",
            new
            {
                c.CustomerId,
                CustomerPhone   = c.CustomerPhone   ?? string.Empty,
                CustomerAddress = c.CustomerAddress ?? string.Empty,
                CustomerEmail   = c.CustomerEmail   ?? string.Empty,
                CustomerNotes   = c.CustomerNotes   ?? string.Empty
            });
    }

    public async Task DeleteAsync(int id)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync("UPDATE customer SET is_active=0 WHERE customerid=@id", new { id });
    }

    public async Task<decimal> GetOutstandingBalanceAsync(int customerId)
    {
        using var conn = _db.CreateConnection();
        return await conn.QuerySingleAsync<decimal>(@"
            SELECT IFNULL(SUM(balance), 0)
            FROM invoices
            WHERE customerid=@id AND balance > 0 AND is_void=0",
            new { id = customerId });
    }

    public async Task<List<CustomerPayment>> GetPaymentHistoryAsync(int customerId)
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<CustomerPayment>(@"
            SELECT cp.cp_id AS CpId, cp.customerid AS CustomerId,
                   c.customername AS CustomerName, cp.invoice_id AS InvoiceId,
                   cp.amount_received AS AmountReceived, cp.payment_date AS PaymentDate,
                   cp.payment_method AS PaymentMethod, cp.payment_notes AS PaymentNotes
            FROM customer_payments cp
            JOIN customer c ON cp.customerid=c.customerid
            WHERE cp.customerid=@id ORDER BY cp.payment_date DESC",
            new { id = customerId });
        return r.ToList();
    }

    public async Task RecordPaymentAsync(CustomerPayment cp)
    {
        using var conn = _db.CreateConnection();
        await conn.OpenAsync();
        using var tx = await conn.BeginTransactionAsync();
        try
        {
            await conn.ExecuteAsync(@"
                INSERT INTO customer_payments(customerid, invoice_id, amount_received, payment_date, payment_method, payment_notes)
                VALUES(@CustomerId, @InvoiceId, @AmountReceived, @PaymentDate,
                       NULLIF(@PaymentMethod, ''), NULLIF(@PaymentNotes, ''))",
                new
                {
                    cp.CustomerId,
                    InvoiceId     = cp.InvoiceId,
                    cp.AmountReceived,
                    cp.PaymentDate,
                    PaymentMethod = cp.PaymentMethod ?? string.Empty,
                    PaymentNotes  = cp.PaymentNotes  ?? string.Empty
                }, tx);

            if (cp.InvoiceId.HasValue)
            {
                // Payment against a specific invoice
                await conn.ExecuteAsync(@"
                    UPDATE invoices
                    SET amount_payed = amount_payed + @amt,
                        balance      = GREATEST(0, balance - @amt)
                    WHERE invoice_id = @iid",
                    new { amt = cp.AmountReceived, iid = cp.InvoiceId.Value }, tx);
            }
            else
            {
                // General payment against the customer's balance — apply FIFO
                // (oldest invoice first) across all of their open invoices.
                var openInvoices = (await conn.QueryAsync<OpenInvoiceRow>(@"
                    SELECT invoice_id AS InvoiceId, balance AS Balance
                    FROM invoices
                    WHERE customerid=@id AND balance>0 AND is_void=0
                    ORDER BY invoice_date, invoice_id",
                    new { id = cp.CustomerId }, tx)).ToList();

                decimal remaining = cp.AmountReceived;
                foreach (var inv in openInvoices)
                {
                    if (remaining <= 0) break;
                    decimal applied = Math.Min(remaining, inv.Balance);
                    await conn.ExecuteAsync(@"
                        UPDATE invoices
                        SET amount_payed = amount_payed + @amt, balance = balance - @amt
                        WHERE invoice_id = @iid",
                        new { amt = applied, iid = inv.InvoiceId }, tx);
                    remaining -= applied;
                }
            }

            await tx.CommitAsync();
        }
        catch { await tx.RollbackAsync(); throw; }
    }

    record OpenInvoiceRow(int InvoiceId, decimal Balance);
}
