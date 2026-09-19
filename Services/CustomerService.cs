using System.Text.RegularExpressions;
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
                   IFNULL(date_acquired, DATE(created_at)) AS DateAcquired,
                   is_active AS IsActive, created_at AS CreatedAt
            FROM customer WHERE is_active=1 ORDER BY customername LIMIT 500");
        return r.ToList();
    }

    public async Task<List<Customer>> SearchAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim().Length < 2)
            return new();
        text = text.Trim();
        if (text.Length > 100) text = text[..100];

        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<Customer>(@"
            SELECT customerid AS CustomerId, customername AS CustomerName,
                   customerphone AS CustomerPhone, customeraddress AS CustomerAddress,
                   customer_email AS CustomerEmail,
                   IFNULL(date_acquired, DATE(created_at)) AS DateAcquired,
                   is_active AS IsActive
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
        c.CustomerName = c.CustomerName.Trim();
        if (c.CustomerName.Length > 200) c.CustomerName = c.CustomerName[..200];

        c.CustomerPhone = SanitizePhone(c.CustomerPhone) ?? "";
        c.CustomerEmail = ValidateEmail(c.CustomerEmail);
        c.CustomerAddress = TrimField(c.CustomerAddress, 500);
        c.CustomerNotes = TrimField(c.CustomerNotes, 1000);

        if (c.DateAcquired == default || c.DateAcquired > DateTime.Today)
            c.DateAcquired = DateTime.Today;

        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"
            INSERT INTO customer(customername, customerphone, customeraddress,
                                 customer_email, customer_notes, date_acquired)
            VALUES(@CustomerName,
                   NULLIF(@CustomerPhone, ''),
                   NULLIF(@CustomerAddress, ''),
                   NULLIF(@CustomerEmail, ''),
                   NULLIF(@CustomerNotes, ''),
                   @DateAcquired)",
            new
            {
                c.CustomerName,
                CustomerPhone   = c.CustomerPhone   ?? string.Empty,
                CustomerAddress = c.CustomerAddress ?? string.Empty,
                CustomerEmail   = c.CustomerEmail   ?? string.Empty,
                CustomerNotes   = c.CustomerNotes   ?? string.Empty,
                c.DateAcquired
            });
        return await conn.QuerySingleAsync<int>("SELECT LAST_INSERT_ID()");
    }

    public async Task UpdateAsync(Customer c)
    {
        if (c.CustomerId <= 0)
            throw new ArgumentException("Invalid customer.");
        if (string.IsNullOrWhiteSpace(c.CustomerName))
            throw new ArgumentException("Customer name is required.");
        c.CustomerName = c.CustomerName.Trim();
        if (c.CustomerName.Length > 200) c.CustomerName = c.CustomerName[..200];

        c.CustomerPhone = SanitizePhone(c.CustomerPhone) ?? "";
        c.CustomerEmail = ValidateEmail(c.CustomerEmail);
        c.CustomerAddress = TrimField(c.CustomerAddress, 500);
        c.CustomerNotes = TrimField(c.CustomerNotes, 1000);

        if (c.DateAcquired == default || c.DateAcquired > DateTime.Today)
            c.DateAcquired = DateTime.Today;

        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"
            UPDATE customer
            SET customername    = @CustomerName,
                customerphone   = NULLIF(@CustomerPhone, ''),
                customeraddress = NULLIF(@CustomerAddress, ''),
                customer_email  = NULLIF(@CustomerEmail, ''),
                customer_notes  = NULLIF(@CustomerNotes, ''),
                date_acquired   = @DateAcquired
            WHERE customerid=@CustomerId",
            new
            {
                c.CustomerId,
                c.CustomerName,
                CustomerPhone   = c.CustomerPhone   ?? string.Empty,
                CustomerAddress = c.CustomerAddress ?? string.Empty,
                CustomerEmail   = c.CustomerEmail   ?? string.Empty,
                CustomerNotes   = c.CustomerNotes   ?? string.Empty,
                c.DateAcquired
            });
    }

    public async Task DeleteAsync(int id)
    {
        if (id <= 0) throw new ArgumentException("Invalid customer.");
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync("UPDATE customer SET is_active=0 WHERE customerid=@id", new { id });
    }

    public async Task<decimal> GetOutstandingBalanceAsync(int customerId)
    {
        if (customerId <= 0) return 0;
        using var conn = _db.CreateConnection();
        return await conn.QuerySingleAsync<decimal>(@"
            SELECT IFNULL(SUM(balance), 0)
            FROM invoices
            WHERE customerid=@id AND balance > 0 AND is_void=0",
            new { id = customerId });
    }

    public async Task<List<CustomerPayment>> GetPaymentHistoryAsync(int customerId)
    {
        if (customerId <= 0) return new();
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<CustomerPayment>(@"
            SELECT cp.cp_id AS CpId, cp.customerid AS CustomerId,
                   c.customername AS CustomerName, cp.invoice_id AS InvoiceId,
                   cp.amount_received AS AmountReceived, cp.payment_date AS PaymentDate,
                   cp.payment_method AS PaymentMethod, cp.payment_notes AS PaymentNotes
            FROM customer_payments cp
            JOIN customer c ON cp.customerid=c.customerid
            WHERE cp.customerid=@id ORDER BY cp.payment_date DESC LIMIT 100",
            new { id = customerId });
        return r.ToList();
    }

    public async Task RecordPaymentAsync(CustomerPayment cp)
    {
        if (cp.CustomerId <= 0)
            throw new ArgumentException("Invalid customer.");
        if (cp.AmountReceived <= 0)
            throw new ArgumentException("Payment amount must be greater than zero.");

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
                await conn.ExecuteAsync(@"
                    UPDATE invoices
                    SET amount_payed = amount_payed + @amt,
                        balance      = GREATEST(0, balance - @amt)
                    WHERE invoice_id = @iid",
                    new { amt = cp.AmountReceived, iid = cp.InvoiceId.Value }, tx);
            }
            else
            {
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

    public async Task VoidPaymentAsync(int cpId)
    {
        using var conn = _db.CreateConnection();
        await conn.OpenAsync();
        using var tx = await conn.BeginTransactionAsync();
        try
        {
            var payment = await conn.QueryFirstOrDefaultAsync<dynamic>(
                "SELECT cp_id, customerid, invoice_id, amount_received FROM customer_payments WHERE cp_id=@id",
                new { id = cpId }, tx);
            if (payment == null) throw new ArgumentException("Payment not found.");

            decimal amount = (decimal)payment.amount_received;
            int? invoiceId = (int?)payment.invoice_id;

            if (invoiceId.HasValue)
            {
                await conn.ExecuteAsync(@"
                    UPDATE invoices
                    SET amount_payed = GREATEST(0, amount_payed - @amt),
                        balance      = balance + @amt
                    WHERE invoice_id = @iid AND is_void = 0",
                    new { amt = amount, iid = invoiceId.Value }, tx);
            }

            await conn.ExecuteAsync(
                "DELETE FROM customer_payments WHERE cp_id=@id",
                new { id = cpId }, tx);

            await tx.CommitAsync();
        }
        catch { await tx.RollbackAsync(); throw; }
    }

    record OpenInvoiceRow(int InvoiceId, decimal Balance);

    static string? SanitizePhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;
        phone = Regex.Replace(phone.Trim(), @"[^\d+\s\-]", "");
        return phone.Length > 20 ? phone[..20] : (phone.Length == 0 ? null : phone);
    }

    static string? ValidateEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        email = email.Trim();
        if (email.Length > 255) return null;
        return Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$") ? email : null;
    }

    static string? TrimField(string? val, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(val)) return null;
        val = val.Trim();
        return val.Length > maxLen ? val[..maxLen] : val;
    }
}
