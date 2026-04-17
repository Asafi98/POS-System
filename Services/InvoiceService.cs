using Dapper;
using HusnaPOS.Data;
using HusnaPOS.Models;

namespace HusnaPOS.Services;

public class InvoiceService
{
    private readonly DbConnectionFactory _db;
    public InvoiceService(DbConnectionFactory db) => _db = db;

    public async Task<List<Invoice>> GetByDateRangeAsync(DateTime start, DateTime end)
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<Invoice>(@"
            SELECT i.invoice_id AS InvoiceId, i.customerid AS CustomerId,
                   i.customername AS CustomerName, o.outlet_name AS OutletName,
                   i.outlet_id AS OutletId, i.is_doorstep AS IsDoorstep,
                   i.payment_type AS PaymentType, i.subtotal AS Subtotal,
                   i.discount_pct AS DiscountPct, i.discount_amount AS DiscountAmount,
                   i.total_amount AS TotalAmount, i.amount_payed AS AmountPayed,
                   i.balance AS Balance, i.trial_date AS TrialDate,
                   i.invoice_date AS InvoiceDate, i.invoice_notes AS InvoiceNotes,
                   i.created_by AS CreatedBy, i.is_void AS IsVoid,
                   (SELECT COUNT(*) FROM invoice_items ii WHERE ii.invoice_id=i.invoice_id) AS ItemCount
            FROM invoices i
            LEFT JOIN outlets o ON i.outlet_id=o.outlet_id
            WHERE i.invoice_date BETWEEN @s AND @e AND i.is_void=0
            ORDER BY i.invoice_date DESC, i.invoice_id DESC",
            new { s = start, e = end });
        return r.ToList();
    }

    public async Task<Invoice?> GetByIdAsync(int id)
    {
        using var conn = _db.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<Invoice>(@"
            SELECT i.invoice_id AS InvoiceId, i.customerid AS CustomerId,
                   i.customername AS CustomerName, o.outlet_name AS OutletName,
                   i.outlet_id AS OutletId, i.is_doorstep AS IsDoorstep,
                   i.payment_type AS PaymentType, i.subtotal AS Subtotal,
                   i.discount_pct AS DiscountPct, i.discount_amount AS DiscountAmount,
                   i.total_amount AS TotalAmount, i.amount_payed AS AmountPayed,
                   i.balance AS Balance, i.trial_date AS TrialDate,
                   i.invoice_date AS InvoiceDate, i.invoice_notes AS InvoiceNotes,
                   i.created_by AS CreatedBy, i.is_void AS IsVoid
            FROM invoices i
            LEFT JOIN outlets o ON i.outlet_id=o.outlet_id
            WHERE i.invoice_id=@id", new { id });
    }

    public async Task<List<InvoiceItem>> GetItemsAsync(int invoiceId)
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<InvoiceItem>(@"
            SELECT item_id AS ItemId, invoice_id AS InvoiceId, pro_id AS ProId,
                   product_name AS ProductName, product_cost AS ProductCost,
                   unit_price AS UnitPrice, quantity AS Quantity,
                   line_total AS LineTotal, line_profit AS LineProfit,
                   item_notes AS ItemNotes
            FROM invoice_items WHERE invoice_id=@id", new { id = invoiceId });
        return r.ToList();
    }

    public async Task<List<Invoice>> GetByCustomerAsync(int customerId, DateTime start, DateTime end)
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<Invoice>(@"
            SELECT i.invoice_id AS InvoiceId, i.customerid AS CustomerId,
                   i.customername AS CustomerName, o.outlet_name AS OutletName,
                   i.payment_type AS PaymentType, i.total_amount AS TotalAmount,
                   i.amount_payed AS AmountPayed, i.balance AS Balance,
                   i.invoice_date AS InvoiceDate, i.is_void AS IsVoid
            FROM invoices i
            LEFT JOIN outlets o ON i.outlet_id=o.outlet_id
            WHERE i.customerid=@cid AND i.invoice_date BETWEEN @s AND @e AND i.is_void=0
            ORDER BY i.invoice_date DESC",
            new { cid = customerId, s = start, e = end });
        return r.ToList();
    }

    public async Task<int> InsertAsync(Invoice inv, List<CartItem> cartItems, bool isWalkIn)
    {
        using var conn = _db.CreateConnection();
        await conn.OpenAsync();
        using var tx = await conn.BeginTransactionAsync();
        try
        {
            decimal subtotal  = cartItems.Sum(x => x.Total);
            decimal discAmt   = subtotal * (inv.DiscountPct / 100);
            decimal total     = subtotal - discAmt;
            decimal balance   = total - inv.AmountPayed;

            // MySQL Fix: Removed OUTPUT INSERTED
            await conn.ExecuteAsync(@"
                INSERT INTO invoices(customerid, customername, outlet_id, is_doorstep, payment_type,
                    subtotal, discount_pct, discount_amount, total_amount, amount_payed,
                    balance, trial_date, invoice_date, invoice_notes, created_by)
                VALUES(@CustomerId, @CustomerName, @OutletId, @IsDoorstep, @PaymentType,
                    @subtotal, @DiscountPct, @discAmt, @total, @AmountPayed,
                    @balance, @TrialDate, @invDate, @InvoiceNotes, @CreatedBy)",
                new
                {
                    CustomerId   = inv.CustomerId,
                    CustomerName = inv.CustomerName,
                    OutletId     = inv.OutletId,
                    IsDoorstep   = inv.IsDoorstep,
                    PaymentType  = inv.PaymentType,
                    subtotal,
                    DiscountPct  = inv.DiscountPct,
                    discAmt,
                    total,
                    AmountPayed  = inv.AmountPayed,
                    balance,
                    TrialDate    = inv.TrialDate,
                    invDate      = DateTime.Today,
                    InvoiceNotes = inv.InvoiceNotes,
                    CreatedBy    = inv.CreatedBy
                }, tx);

            // MySQL Fix: Get last inserted ID
            int newInvoiceId = await conn.QuerySingleAsync<int>("SELECT LAST_INSERT_ID()", transaction: tx);

            foreach (var item in cartItems)
            {
                await conn.ExecuteAsync(@"
                    INSERT INTO invoice_items(invoice_id, pro_id, product_name, product_cost, unit_price, quantity, item_notes)
                    VALUES(@invoiceId, @ProId, @Name, @Cost, @Price, @Quantity, @Notes)",
                    new
                    {
                        invoiceId = newInvoiceId,
                        item.ProId,
                        item.Name,
                        Cost     = item.Cost,
                        item.Price,
                        item.Quantity,
                        Notes    = item.Notes ?? (object)DBNull.Value
                    }, tx);
            }

            if (inv.TrialDate.HasValue)
            {
                var delivery = inv.TrialDate.Value.AddDays(7);
                // MySQL Fix: Removed OUTPUT INSERTED
                await conn.ExecuteAsync(@"
                    INSERT INTO orders(invoice_id, customerid, customername, outlet_id, order_status, trial_date, delivery_date)
                    VALUES(@iid, @cid, @cname, @oid, 'Pending', @trial, @delivery)",
                    new
                    {
                        iid      = newInvoiceId,
                        cid      = inv.CustomerId,
                        cname    = inv.CustomerName,
                        oid      = inv.OutletId,
                        trial    = inv.TrialDate,
                        delivery
                    }, tx);

                // MySQL Fix: Get last inserted ID
                int orderId = await conn.QuerySingleAsync<int>("SELECT LAST_INSERT_ID()", transaction: tx);

                foreach (var item in cartItems)
                {
                    await conn.ExecuteAsync(@"
                        INSERT INTO order_items(order_id, pro_id, product_name, quantity)
                        VALUES(@oid, @pid, @pname, @qty)",
                        new { oid = orderId, pid = item.ProId, pname = item.Name, qty = item.Quantity }, tx);
                }
            }

            await tx.CommitAsync();
            return newInvoiceId;
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    public async Task VoidAsync(int id)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync("UPDATE invoices SET is_void=1 WHERE invoice_id=@id", new { id });
    }

    public async Task<int> InsertRefundAsync(int invoiceId, decimal amount, string reason, List<InvoiceItem> items)
    {
        using var conn = _db.CreateConnection();
        await conn.OpenAsync();
        using var tx = await conn.BeginTransactionAsync();
        try
        {
            // MySQL Fix: Removed OUTPUT INSERTED
            await conn.ExecuteAsync(@"
                INSERT INTO refunds(invoice_id, refund_amount, refund_reason, refund_date)
                VALUES(@iid, @amt, @reason, @today)",
                new { iid = invoiceId, amt = amount, reason, today = DateTime.Today }, tx);

            // MySQL Fix: Get last inserted ID
            int refundId = await conn.QuerySingleAsync<int>("SELECT LAST_INSERT_ID()", transaction: tx);

            foreach (var item in items)
            {
                await conn.ExecuteAsync(@"
                    INSERT INTO refund_items(refund_id, item_id, product_name, quantity, refund_amount)
                    VALUES(@rid, @iid, @pname, @qty, @amt)",
                    new
                    {
                        rid   = refundId,
                        iid   = item.ItemId,
                        pname = item.ProductName,
                        qty   = item.Quantity,
                        amt   = item.UnitPrice * item.Quantity
                    }, tx);
            }

            await tx.CommitAsync();
            return refundId;
        }
        catch { await tx.RollbackAsync(); throw; }
    }

    public async Task<List<Refund>> GetRefundsAsync(DateTime start, DateTime end)
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<Refund>(@"
            SELECT r.refund_id AS RefundId, r.invoice_id AS InvoiceId,
                   r.refund_amount AS RefundAmount, r.refund_reason AS RefundReason,
                   r.refund_date AS RefundDate, r.processed_by AS ProcessedBy
            FROM refunds r
            WHERE r.refund_date BETWEEN @s AND @e
            ORDER BY r.refund_date DESC", new { s = start, e = end });
        return r.ToList();
    }
}
