using Dapper;
using HusnaPOS.Data;
using HusnaPOS.Models;

namespace HusnaPOS.Services;

public class InvoiceService
{
    private readonly DbConnectionFactory _db;
    public InvoiceService(DbConnectionFactory db) => _db = db;

    // ──────────────────────────────────────────────────────────────────────────
    // NOTE: invoice_type column is NOT queried from DB to stay compatible with
    //       existing schemas that don't have this column yet. InvoiceType on
    //       the model defaults to "Sale"; Recovery invoices set it in code.
    // ──────────────────────────────────────────────────────────────────────────

    public async Task<List<Invoice>> GetByDateRangeAsync(DateTime start, DateTime end, int limit = 1000)
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<Invoice>(@"
            SELECT i.invoice_id AS InvoiceId, i.customerid AS CustomerId,
                   i.customername AS CustomerName, c.customerphone AS CustomerPhone,
                   o.outlet_name AS OutletName,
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
            LEFT JOIN customer c ON i.customerid=c.customerid
            WHERE i.invoice_date BETWEEN @s AND @e AND i.is_void=0
            ORDER BY i.invoice_date DESC, i.invoice_id DESC
            LIMIT @limit",
            new { s = start, e = end, limit });
        // InvoiceType defaults to "Sale" on the model — good enough without the DB column
        return r.ToList();
    }

    // Searches ALL invoices (regardless of date) by customer name or phone number.
    public async Task<List<Invoice>> SearchByCustomerAsync(string text, int limit = 1000)
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<Invoice>(@"
            SELECT i.invoice_id AS InvoiceId, i.customerid AS CustomerId,
                   i.customername AS CustomerName, c.customerphone AS CustomerPhone,
                   o.outlet_name AS OutletName,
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
            LEFT JOIN customer c ON i.customerid=c.customerid
            WHERE i.is_void=0 AND (i.customername LIKE @t OR c.customerphone LIKE @t)
            ORDER BY i.invoice_date DESC, i.invoice_id DESC
            LIMIT @limit",
            new { t = $"%{text}%", limit });
        return r.ToList();
    }

    // Creates a Recovery Payment invoice (balance recovery, no DB column needed)
    public async Task<int> InsertRecoveryAsync(int customerId, string customerName, decimal amount,
        string paymentMethod, int? linkedInvoiceId, string? notes, string? createdBy)
    {
        using var conn = _db.CreateConnection();
        await conn.OpenAsync();
        using var tx = await conn.BeginTransactionAsync();
        try
        {
            // Insert invoice WITHOUT invoice_type column (not in DB)
            await conn.ExecuteAsync(@"
                INSERT INTO invoices(customerid, customername, payment_type, subtotal,
                    discount_pct, discount_amount, total_amount, amount_payed,
                    balance, invoice_date, invoice_notes, created_by)
                VALUES(@cid, @cname, @payMethod, @amt,
                    0, 0, @amt, @amt,
                    0, @today, @notes, @createdBy)",
                new
                {
                    cid       = customerId,
                    cname     = customerName,
                    payMethod = paymentMethod,
                    amt       = amount,
                    today     = DateTime.Today,
                    notes     = notes ?? (object)DBNull.Value,
                    createdBy = createdBy ?? (object)DBNull.Value
                }, tx);

            int newId = await conn.QuerySingleAsync<int>("SELECT LAST_INSERT_ID()", transaction: tx);

            // Reduce balance on the linked invoice if provided
            if (linkedInvoiceId.HasValue)
            {
                await conn.ExecuteAsync(@"
                    UPDATE invoices
                    SET amount_payed = amount_payed + @amt,
                        balance      = GREATEST(0, balance - @amt)
                    WHERE invoice_id = @iid",
                    new { amt = amount, iid = linkedInvoiceId.Value }, tx);
            }

            // Record in customer_payments using the RECOVERY invoice id (not linked)
            // to prevent double-counting in reports
            await conn.ExecuteAsync(@"
                INSERT INTO customer_payments(customerid, invoice_id, amount_received,
                    payment_date, payment_method, payment_notes)
                VALUES(@cid, @iid, @amt, @today, @payMethod, @notes)",
                new
                {
                    cid       = customerId,
                    iid       = newId,
                    amt       = amount,
                    today     = DateTime.Today,
                    payMethod = paymentMethod,
                    notes     = notes ?? (object)DBNull.Value
                }, tx);

            await tx.CommitAsync();
            return newId;
        }
        catch { await tx.RollbackAsync(); throw; }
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
                   i.created_by AS CreatedBy, i.is_void AS IsVoid,
                   (SELECT COUNT(*) FROM invoice_items ii WHERE ii.invoice_id=i.invoice_id) AS ItemCount
            FROM invoices i
            LEFT JOIN outlets o ON i.outlet_id=o.outlet_id
            WHERE i.invoice_id=@id", new { id });
    }

    public async Task<DateTime?> GetDeliveryDateAsync(int invoiceId)
    {
        using var conn = _db.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<DateTime?>(
            "SELECT delivery_date FROM orders WHERE invoice_id=@id LIMIT 1",
            new { id = invoiceId });
    }

    public async Task<string?> GetBookNoForInvoiceAsync(int invoiceId)
    {
        using var conn = _db.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<string?>(
            "SELECT book_no FROM orders WHERE invoice_id=@id LIMIT 1",
            new { id = invoiceId });
    }

    public async Task<List<InvoiceItem>> GetItemsAsync(int invoiceId)
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<InvoiceItem>(@"
            SELECT item_id AS ItemId, invoice_id AS InvoiceId, pro_id AS ProId,
                   product_name AS ProductName, product_cost AS ProductCost,
                   unit_price AS UnitPrice, quantity AS Quantity,
                   (unit_price * quantity) AS LineTotal,
                   ((unit_price - product_cost) * quantity) AS LineProfit,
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

    public async Task<OutsourceRules> GetOutsourceRulesAsync()
    {
        using var conn = _db.CreateConnection();
        await conn.OpenAsync();
        return await LoadOutsourceRulesAsync(conn, null);
    }

    static async Task<OutsourceRules> LoadOutsourceRulesAsync(System.Data.Common.DbConnection conn, System.Data.Common.DbTransaction? tx)
    {
        var types = await conn.QueryAsync<string>(
            "SELECT garment_type FROM outsource_settings WHERE is_active=1 AND garment_type IS NOT NULL", transaction: tx);
        var names = await conn.QueryAsync<string>(
            "SELECT article_name FROM outsource_articles WHERE is_active=1", transaction: tx);
        var rules = new OutsourceRules();
        foreach (var t in types) rules.GarmentTypes.Add(t.Trim());
        foreach (var n in names) rules.ArticleNames.Add(n.Trim());
        return rules;
    }

    public async Task<int> InsertAsync(Invoice inv, List<CartItem> cartItems, DateTime? deliveryDate, string? bookNo = null)
    {
        if (cartItems == null || cartItems.Count == 0)
            throw new ArgumentException("Cannot create an invoice with no items.");
        if (inv.AmountPayed < 0)
            throw new ArgumentException("Amount paid cannot be negative.");
        using var conn = _db.CreateConnection();
        await conn.OpenAsync();
        using var tx = await conn.BeginTransactionAsync();
        try
        {
            decimal subtotal  = cartItems.Sum(x => x.Total);
            decimal discPct   = Math.Clamp(inv.DiscountPct, 0, 100);
            decimal discAmt   = inv.DiscountAmount > 0 ? Math.Min(inv.DiscountAmount, subtotal) : subtotal * (discPct / 100);
            decimal total     = Math.Max(0, subtotal - discAmt);
            decimal balance   = total - inv.AmountPayed;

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
                    DiscountPct  = discPct,
                    discAmt,
                    total,
                    AmountPayed  = inv.AmountPayed,
                    balance,
                    TrialDate    = inv.TrialDate,
                    invDate      = DateTime.Today,
                    InvoiceNotes = inv.InvoiceNotes,
                    CreatedBy    = inv.CreatedBy
                }, tx);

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

                // Deduct sold quantity from stock for this outlet (only when both are known)
                if (item.ProId.HasValue && inv.OutletId.HasValue)
                {
                    await conn.ExecuteAsync(@"
                        UPDATE stocks
                        SET quantity_sold = quantity_sold + @qty, last_updated = NOW()
                        WHERE pro_id = @pid AND outlet_id = @oid",
                        new { qty = item.Quantity, pid = item.ProId.Value, oid = inv.OutletId.Value }, tx);
                }
            }

            var rules = await LoadOutsourceRulesAsync(conn, tx);

            // An Order is created whenever the cart has an "Unstitched" item (a stitching/tailoring
            // job), an outsourced item (whatever its category), or a trial date was set.
            // Delivery Date is required by the caller in that case.
            bool hasOrderItem = cartItems.Any(c =>
                string.Equals(c.Category, "Unstitched", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(c.Category, "Services", StringComparison.OrdinalIgnoreCase) ||
                rules.Matches(c.Name, c.GarmentType));

            if (inv.TrialDate.HasValue || hasOrderItem)
            {
                await conn.ExecuteAsync(@"
                    INSERT INTO orders(invoice_id, customerid, customername, outlet_id, order_status, trial_date, delivery_date, book_no)
                    VALUES(@iid, @cid, @cname, @oid, 'Pending', @trial, @delivery, NULLIF(@bno, ''))",
                    new
                    {
                        iid      = newInvoiceId,
                        cid      = inv.CustomerId,
                        cname    = inv.CustomerName,
                        oid      = inv.OutletId,
                        trial    = inv.TrialDate,
                        delivery = deliveryDate,
                        bno      = bookNo ?? ""
                    }, tx);

                int orderId = await conn.QuerySingleAsync<int>("SELECT LAST_INSERT_ID()", transaction: tx);

                await conn.ExecuteAsync(@"
                    INSERT INTO order_status_history(order_id, status, changed_by)
                    VALUES(@oid, 'Pending', NULLIF(@by, ''))",
                    new { oid = orderId, by = inv.CreatedBy ?? string.Empty }, tx);

                foreach (var item in cartItems)
                {
                    bool isOutsrc = rules.Matches(item.Name, item.GarmentType);

                    await conn.ExecuteAsync(@"
                        INSERT INTO order_items(order_id, pro_id, product_name, quantity,
                            item_status, garment_type, is_outsourced, outsource_book_no)
                        VALUES(@oid, @pid, @pname, @qty, 'Pending', @gt, @iso, NULLIF(@obn, ''))",
                        new { oid = orderId, pid = item.ProId, pname = item.Name,
                              qty = item.Quantity,
                              gt = item.GarmentType ?? (object)DBNull.Value,
                              iso = isOutsrc,
                              obn = isOutsrc ? (item.OutsourceBookNo ?? "").Trim() : "" }, tx);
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

    public async Task VoidAsync(int id, string? voidedBy = null, string? voidReason = null)
    {
        using var conn = _db.CreateConnection();
        await conn.OpenAsync();
        using var tx = await conn.BeginTransactionAsync();
        try
        {
            var outletId = await conn.QueryFirstOrDefaultAsync<int?>(
                "SELECT outlet_id FROM invoices WHERE invoice_id=@id", new { id }, tx);

            var items = await conn.QueryAsync<(int? ProId, int Quantity)>(
                "SELECT pro_id AS ProId, quantity AS Quantity FROM invoice_items WHERE invoice_id=@id",
                new { id }, tx);

            foreach (var item in items)
            {
                if (item.ProId.HasValue && outletId.HasValue)
                {
                    await conn.ExecuteAsync(@"
                        UPDATE stocks
                        SET quantity_sold = GREATEST(0, quantity_sold - @qty), last_updated = NOW()
                        WHERE pro_id = @pid AND outlet_id = @oid",
                        new { qty = item.Quantity, pid = item.ProId.Value, oid = outletId.Value }, tx);
                }
            }

            await conn.ExecuteAsync(@"
                UPDATE invoices SET is_void=1,
                    voided_by  = @vby,
                    void_reason = @vr,
                    voided_at  = NOW()
                WHERE invoice_id=@id",
                new { id, vby = voidedBy ?? (object)DBNull.Value,
                      vr = voidReason ?? (object)DBNull.Value }, tx);

            // Cancel any linked orders so they don't appear in factory
            await conn.ExecuteAsync(
                "UPDATE orders SET order_status='Cancelled' WHERE invoice_id=@id",
                new { id }, tx);
            await conn.ExecuteAsync(@"
                UPDATE order_items oi
                INNER JOIN orders o ON oi.order_id = o.order_id
                SET oi.item_status='Cancelled'
                WHERE o.invoice_id=@id",
                new { id }, tx);

            await tx.CommitAsync();
        }
        catch { await tx.RollbackAsync(); throw; }
    }

    public async Task<int> InsertRefundAsync(int invoiceId, decimal amount, string reason, List<InvoiceItem> items)
    {
        using var conn = _db.CreateConnection();
        await conn.OpenAsync();
        using var tx = await conn.BeginTransactionAsync();
        try
        {
            var outletId = await conn.QueryFirstOrDefaultAsync<int?>(
                "SELECT outlet_id FROM invoices WHERE invoice_id=@id", new { id = invoiceId }, tx);

            await conn.ExecuteAsync(@"
                INSERT INTO refunds(invoice_id, refund_amount, refund_reason, refund_date)
                VALUES(@iid, @amt, @reason, @today)",
                new { iid = invoiceId, amt = amount, reason, today = DateTime.Today }, tx);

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

                if (item.ProId.HasValue && outletId.HasValue)
                {
                    await conn.ExecuteAsync(@"
                        UPDATE stocks
                        SET quantity_sold = GREATEST(0, quantity_sold - @qty), last_updated = NOW()
                        WHERE pro_id = @pid AND outlet_id = @oid",
                        new { qty = item.Quantity, pid = item.ProId.Value, oid = outletId.Value }, tx);
                }
            }

            // Adjust invoice balance to reflect the refund
            await conn.ExecuteAsync(@"
                UPDATE invoices
                SET amount_payed = GREATEST(0, amount_payed - @amt),
                    balance      = balance + @amt
                WHERE invoice_id = @iid",
                new { amt = amount, iid = invoiceId }, tx);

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
