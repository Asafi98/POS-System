using Dapper;
using HusnaPOS.Data;
using HusnaPOS.Models;
using System.Data;

namespace HusnaPOS.Services;

// ─────────────────────────────────────────
public class OrderService
{
    private readonly DbConnectionFactory _db;
    public OrderService(DbConnectionFactory db) => _db = db;

    public async Task<List<Order>> GetPendingAsync()
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<Order>(@"
            SELECT o.order_id AS OrderId, o.book_no AS BookNo, o.invoice_id AS InvoiceId,
                   o.customerid AS CustomerId, o.customername AS CustomerName,
                   o.outlet_id AS OutletId, ol.outlet_name AS OutletName,
                   o.order_status AS OrderStatus, o.trial_date AS TrialDate,
                   o.delivery_date AS DeliveryDate, o.order_notes AS OrderNotes,
                   o.created_at AS CreatedAt
            FROM orders o
            LEFT JOIN outlets ol ON o.outlet_id=ol.outlet_id
            WHERE o.order_status NOT IN ('Delivered','Cancelled')
              AND DATEDIFF(o.delivery_date, CURDATE()) <= 7
              AND o.delivery_date >= CURDATE()
            ORDER BY o.delivery_date ASC");
        return r.ToList();
    }

    public async Task<List<OrderItem>> GetItemsAsync(int orderId)
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<OrderItem>(@"
            SELECT oi.order_item_id AS OrderItemId, oi.order_id AS OrderId,
                   oi.pro_id AS ProId, oi.product_name AS ProductName,
                   IFNULL(p.pro_cat, '') AS ProCat,
                   oi.quantity AS Quantity,
                   IFNULL(oi.cancelled_qty, 0) AS CancelledQty,
                   oi.item_notes AS ItemNotes,
                   IFNULL(oi.item_status, 'Pending') AS ItemStatus,
                   oi.garment_type AS GarmentType,
                   IFNULL(oi.is_outsourced, 0) AS IsOutsourced,
                   oi.outsource_vendor AS OutsourceVendor,
                   oi.outsource_book_no AS OutsourceBookNo,
                   oi.sent_to_factory_at AS SentToFactoryAt,
                   oi.factory_accepted_at AS FactoryAcceptedAt,
                   oi.sent_to_shop_at AS SentToShopAt
            FROM order_items oi
            LEFT JOIN products p ON oi.pro_id = p.pro_id
            WHERE oi.order_id=@id", new { id = orderId });
        return r.ToList();
    }

    // Updates status for a SINGLE item within an order, then recomputes the order-level status
    public async Task UpdateItemStatusAsync(int orderItemId, string status, string? changedBy = null)
    {
        using var conn = _db.CreateConnection();
        await conn.OpenAsync();
        using var tx = await conn.BeginTransactionAsync();
        try
        {
            var orderId = await conn.QuerySingleAsync<int>(
                "SELECT order_id FROM order_items WHERE order_item_id=@id",
                new { id = orderItemId }, tx);

            await conn.ExecuteAsync(
                "UPDATE order_items SET item_status=@s WHERE order_item_id=@id",
                new { s = status, id = orderItemId }, tx);

            // Track factory-related timestamps
            if (status == "Sent to Factory")
                await conn.ExecuteAsync(
                    "UPDATE order_items SET sent_to_factory_at=NOW() WHERE order_item_id=@id",
                    new { id = orderItemId }, tx);
            else if (status == "Arrived at Factory")
                await conn.ExecuteAsync(
                    "UPDATE order_items SET factory_accepted_at=NOW() WHERE order_item_id=@id",
                    new { id = orderItemId }, tx);
            else if (status == "Sent to Shop")
                await conn.ExecuteAsync(
                    "UPDATE order_items SET sent_to_shop_at=NOW() WHERE order_item_id=@id",
                    new { id = orderItemId }, tx);

            await conn.ExecuteAsync(@"
                INSERT INTO order_status_history(order_id, order_item_id, status, changed_by)
                VALUES(@oid, @iid, @s, NULLIF(@by, ''))",
                new { oid = orderId, iid = orderItemId, s = status,
                      by = changedBy ?? string.Empty }, tx);

            // Recompute order-level status from all item statuses
            var itemStatuses = (await conn.QueryAsync<string>(
                "SELECT item_status FROM order_items WHERE order_id=@id",
                new { id = orderId }, tx)).ToList();

            string orderStatus;
            var distinct = itemStatuses.Distinct().ToList();
            if (distinct.Count == 1)
                orderStatus = distinct[0];
            else if (distinct.All(s => s == "Delivered"))
                orderStatus = "Delivered";
            else if (distinct.All(s => s == "Cancelled"))
                orderStatus = "Cancelled";
            else
                orderStatus = "Partial";

            await conn.ExecuteAsync(
                "UPDATE orders SET order_status=@s WHERE order_id=@id",
                new { s = orderStatus, id = orderId }, tx);

            // Set closed_at when all items are delivered
            if (orderStatus == "Delivered")
                await conn.ExecuteAsync(
                    "UPDATE orders SET closed_at=NOW() WHERE order_id=@id AND closed_at IS NULL",
                    new { id = orderId }, tx);

            await tx.CommitAsync();
        }
        catch { await tx.RollbackAsync(); throw; }
    }

    // Legacy: updates ALL items in an order to the same status (kept for backward compat)
    public async Task UpdateStatusAsync(int orderId, string status, string? changedBy = null)
    {
        using var conn = _db.CreateConnection();
        await conn.OpenAsync();
        using var tx = await conn.BeginTransactionAsync();
        try
        {
            await conn.ExecuteAsync(
                "UPDATE orders SET order_status=@s WHERE order_id=@id",
                new { s = status, id = orderId }, tx);

            await conn.ExecuteAsync(
                "UPDATE order_items SET item_status=@s WHERE order_id=@id",
                new { s = status, id = orderId }, tx);

            await conn.ExecuteAsync(@"
                INSERT INTO order_status_history(order_id, status, changed_by)
                VALUES(@id, @s, NULLIF(@by, ''))",
                new { id = orderId, s = status, by = changedBy ?? string.Empty }, tx);

            if (status == "Delivered")
                await conn.ExecuteAsync(
                    "UPDATE orders SET closed_at=NOW() WHERE order_id=@id AND closed_at IS NULL",
                    new { id = orderId }, tx);

            await tx.CommitAsync();
        }
        catch { await tx.RollbackAsync(); throw; }
    }

    public async Task<bool> IsBookNoDuplicateAsync(string bookNo, int? excludeOrderId = null)
    {
        if (string.IsNullOrWhiteSpace(bookNo)) return false;
        using var conn = _db.CreateConnection();
        var count = await conn.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM orders WHERE book_no=@bno AND (@eid IS NULL OR order_id<>@eid)",
            new { bno = bookNo.Trim(), eid = excludeOrderId });
        return count > 0;
    }

    public async Task UpdateBookNoAsync(int orderId, string? bookNo)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(
            "UPDATE orders SET book_no=NULLIF(@bno, '') WHERE order_id=@id",
            new { bno = bookNo?.Trim() ?? "", id = orderId });
    }

    // Outsourcing sizing-book numbers live on each order line, separate from orders.book_no.
    public async Task<bool> IsOutsourceBookNoDuplicateAsync(string bookNo, int? excludeOrderItemId = null)
    {
        if (string.IsNullOrWhiteSpace(bookNo)) return false;
        using var conn = _db.CreateConnection();
        var count = await conn.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM order_items WHERE outsource_book_no=@bno AND (@eid IS NULL OR order_item_id<>@eid)",
            new { bno = bookNo.Trim(), eid = excludeOrderItemId });
        return count > 0;
    }

    public async Task UpdateOutsourceBookNoAsync(int orderItemId, string? bookNo)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(
            "UPDATE order_items SET outsource_book_no=NULLIF(@bno, '') WHERE order_item_id=@id",
            new { bno = bookNo?.Trim() ?? "", id = orderItemId });
    }

    public async Task CancelItemQuantityAsync(int orderItemId, int cancelQty, string? cancelledBy = null)
    {
        using var conn = _db.CreateConnection();
        await conn.OpenAsync();
        using var tx = await conn.BeginTransactionAsync();
        try
        {
            var item = await conn.QuerySingleAsync<(int OrderId, int Quantity, int CancelledQty)>(
                "SELECT order_id AS OrderId, quantity AS Quantity, IFNULL(cancelled_qty,0) AS CancelledQty FROM order_items WHERE order_item_id=@id",
                new { id = orderItemId }, tx);

            int newCancelled = item.CancelledQty + cancelQty;
            if (newCancelled > item.Quantity)
                throw new InvalidOperationException("Cannot cancel more than ordered quantity.");

            bool fullyCancel = newCancelled == item.Quantity;

            await conn.ExecuteAsync(@"
                UPDATE order_items
                SET cancelled_qty = @cq,
                    item_status = CASE WHEN @full = 1 THEN 'Cancelled' ELSE item_status END
                WHERE order_item_id = @id",
                new { cq = newCancelled, full = fullyCancel ? 1 : 0, id = orderItemId }, tx);

            await conn.ExecuteAsync(@"
                INSERT INTO order_status_history(order_id, order_item_id, status, changed_by)
                VALUES(@oid, @iid, @s, NULLIF(@by, ''))",
                new { oid = item.OrderId, iid = orderItemId,
                      s = fullyCancel ? "Cancelled" : $"Cancelled {cancelQty} qty",
                      by = cancelledBy ?? string.Empty }, tx);

            var itemStatuses = (await conn.QueryAsync<string>(
                "SELECT item_status FROM order_items WHERE order_id=@id",
                new { id = item.OrderId }, tx)).ToList();

            string orderStatus;
            var distinct = itemStatuses.Distinct().ToList();
            if (distinct.Count == 1)
                orderStatus = distinct[0];
            else if (distinct.All(s => s == "Cancelled"))
                orderStatus = "Cancelled";
            else
                orderStatus = "Partial";

            await conn.ExecuteAsync(
                "UPDATE orders SET order_status=@s WHERE order_id=@id",
                new { s = orderStatus, id = item.OrderId }, tx);

            await tx.CommitAsync();
        }
        catch { await tx.RollbackAsync(); throw; }
    }

    public async Task<List<OrderStatusHistory>> GetStatusHistoryAsync(int orderId)
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<OrderStatusHistory>(@"
            SELECT history_id AS HistoryId, order_id AS OrderId,
                   order_item_id AS OrderItemId, status AS Status,
                   changed_at AS ChangedAt, changed_by AS ChangedBy
            FROM order_status_history
            WHERE order_id=@id
            ORDER BY changed_at ASC, history_id ASC", new { id = orderId });
        return r.ToList();
    }

    public async Task<List<OrderStatusHistory>> GetItemStatusHistoryAsync(int orderItemId)
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<OrderStatusHistory>(@"
            SELECT history_id AS HistoryId, order_id AS OrderId,
                   order_item_id AS OrderItemId, status AS Status,
                   changed_at AS ChangedAt, changed_by AS ChangedBy
            FROM order_status_history
            WHERE order_item_id=@id
            ORDER BY changed_at ASC, history_id ASC", new { id = orderItemId });
        return r.ToList();
    }

    // Add a remark to an order item (trial observations, fixing notes, etc.)
    public async Task AddRemarkAsync(int orderId, int orderItemId, string text,
        string? remarkType = null, string? createdBy = null)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"
            INSERT INTO order_item_remarks(order_id, order_item_id, remark_text, remark_type, created_by)
            VALUES(@oid, @iid, @txt, @rt, NULLIF(@by, ''))",
            new { oid = orderId, iid = orderItemId, txt = text,
                  rt = remarkType ?? (object)DBNull.Value,
                  by = createdBy ?? string.Empty });
    }

    public async Task<List<OrderItemRemark>> GetRemarksAsync(int orderItemId)
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<OrderItemRemark>(@"
            SELECT remark_id AS RemarkId, order_id AS OrderId, order_item_id AS OrderItemId,
                   remark_text AS RemarkText, remark_type AS RemarkType,
                   created_at AS CreatedAt, created_by AS CreatedBy
            FROM order_item_remarks
            WHERE order_item_id=@id
            ORDER BY created_at ASC", new { id = orderItemId });
        return r.ToList();
    }

    public async Task<List<OrderItemRemark>> GetOrderRemarksAsync(int orderId)
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<OrderItemRemark>(@"
            SELECT remark_id AS RemarkId, order_id AS OrderId, order_item_id AS OrderItemId,
                   remark_text AS RemarkText, remark_type AS RemarkType,
                   created_at AS CreatedAt, created_by AS CreatedBy
            FROM order_item_remarks
            WHERE order_id=@id
            ORDER BY created_at ASC", new { id = orderId });
        return r.ToList();
    }

    // Get orders where payment is overdue (closed > 2 days ago with unpaid balance)
    public async Task<List<Order>> GetOverduePaymentsAsync()
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<Order>(@"
            SELECT o.order_id AS OrderId, o.book_no AS BookNo, o.invoice_id AS InvoiceId,
                   o.customerid AS CustomerId, o.customername AS CustomerName,
                   o.outlet_id AS OutletId, ol.outlet_name AS OutletName,
                   o.order_status AS OrderStatus, o.trial_date AS TrialDate,
                   o.delivery_date AS DeliveryDate, o.order_notes AS OrderNotes,
                   o.created_at AS CreatedAt, o.closed_at AS ClosedAt
            FROM orders o
            LEFT JOIN outlets ol ON o.outlet_id=ol.outlet_id
            LEFT JOIN invoices i ON o.invoice_id=i.invoice_id
            WHERE o.closed_at IS NOT NULL
              AND DATEDIFF(CURDATE(), o.closed_at) > 2
              AND i.balance > 0
              AND i.is_void = 0
            ORDER BY o.closed_at ASC");
        return r.ToList();
    }

    // Get garment type summary for dashboard
    public async Task<List<GarmentTypeSummary>> GetGarmentTypeSummaryAsync()
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<GarmentTypeSummary>(@"
            SELECT IFNULL(oi.garment_type, 'Unknown') AS GarmentType,
                   SUM(oi.quantity) AS TotalOrdered,
                   SUM(CASE WHEN oi.item_status='Delivered' THEN oi.quantity ELSE 0 END) AS Delivered,
                   SUM(CASE WHEN oi.item_status IN ('In Progress','Arrived at Factory') THEN oi.quantity ELSE 0 END) AS InProgress,
                   SUM(CASE WHEN oi.item_status='Resent for Fixing' THEN oi.quantity ELSE 0 END) AS Returned,
                   SUM(CASE WHEN oi.item_status='Resent for Fixing' THEN oi.quantity ELSE 0 END) AS Altered,
                   SUM(CASE WHEN oi.item_status='Trial Done' THEN oi.quantity ELSE 0 END) AS TrialDone
            FROM order_items oi
            WHERE oi.garment_type IS NOT NULL
            GROUP BY oi.garment_type
            ORDER BY TotalOrdered DESC");
        return r.ToList();
    }

    // Outsource settings CRUD
    public async Task<List<OutsourceSetting>> GetOutsourceSettingsAsync()
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<OutsourceSetting>(@"
            SELECT id AS Id, garment_type AS GarmentType, is_active AS IsActive,
                   created_at AS CreatedAt
            FROM outsource_settings ORDER BY garment_type");
        return r.ToList();
    }

    public async Task AddOutsourceSettingAsync(string garmentType)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(
            "INSERT INTO outsource_settings(garment_type) VALUES(@gt)",
            new { gt = garmentType });
    }

    public async Task RemoveOutsourceSettingAsync(int id)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(
            "UPDATE outsource_settings SET is_active=0 WHERE id=@id",
            new { id });
    }

    public async Task UpdateOutsourceVendorAsync(int orderItemId, string vendor)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(
            "UPDATE order_items SET outsource_vendor=@v WHERE order_item_id=@id",
            new { v = vendor, id = orderItemId });
    }

    // Get items sent to factory (for factory opening dialog)
    public async Task<List<Order>> GetSentToFactoryAsync()
    {
        using var conn = _db.CreateConnection();
        var orders = (await conn.QueryAsync<Order>(@"
            SELECT DISTINCT o.order_id AS OrderId, o.book_no AS BookNo, o.invoice_id AS InvoiceId,
                   o.customerid AS CustomerId, o.customername AS CustomerName,
                   o.outlet_id AS OutletId, ol.outlet_name AS OutletName,
                   o.order_status AS OrderStatus, o.trial_date AS TrialDate,
                   o.delivery_date AS DeliveryDate, o.order_notes AS OrderNotes,
                   o.created_at AS CreatedAt
            FROM orders o
            LEFT JOIN outlets ol ON o.outlet_id=ol.outlet_id
            INNER JOIN order_items oi ON o.order_id=oi.order_id
            WHERE oi.item_status = 'Sent to Factory'
            ORDER BY oi.sent_to_factory_at ASC")).ToList();

        if (orders.Any())
        {
            var ids = orders.Select(o => o.OrderId).ToList();
            var allItems = (await conn.QueryAsync<OrderItem>(@"
                SELECT oi.order_item_id AS OrderItemId, oi.order_id AS OrderId,
                       oi.pro_id AS ProId, oi.product_name AS ProductName,
                       IFNULL(p.pro_cat, '') AS ProCat,
                       oi.quantity AS Quantity,
                       IFNULL(oi.cancelled_qty, 0) AS CancelledQty,
                       oi.item_notes AS ItemNotes,
                       IFNULL(oi.item_status, 'Pending') AS ItemStatus,
                       oi.garment_type AS GarmentType,
                       IFNULL(oi.is_outsourced, 0) AS IsOutsourced,
                       oi.outsource_vendor AS OutsourceVendor,
                       oi.sent_to_factory_at AS SentToFactoryAt,
                       oi.factory_accepted_at AS FactoryAcceptedAt,
                       oi.sent_to_shop_at AS SentToShopAt
                FROM order_items oi
                LEFT JOIN products p ON oi.pro_id = p.pro_id
                WHERE oi.order_id IN @ids AND oi.item_status = 'Sent to Factory'",
                new { ids })).ToList();

            var map = allItems.GroupBy(i => i.OrderId).ToDictionary(g => g.Key, g => g.ToList());
            foreach (var o in orders)
                o.Items = map.TryGetValue(o.OrderId, out var items) ? items : new();
        }

        return orders;
    }

    // Loads all orders with their items pre-populated (for Orders page)
    public async Task<List<Order>> GetAllWithItemsAsync()
    {
        using var conn = _db.CreateConnection();

        var orders = (await conn.QueryAsync<Order>(@"
            SELECT o.order_id AS OrderId, o.book_no AS BookNo, o.invoice_id AS InvoiceId,
                   o.customerid AS CustomerId, o.customername AS CustomerName,
                   o.outlet_id AS OutletId, ol.outlet_name AS OutletName,
                   o.order_status AS OrderStatus, o.trial_date AS TrialDate,
                   o.delivery_date AS DeliveryDate, o.order_notes AS OrderNotes,
                   o.created_at AS CreatedAt, o.closed_at AS ClosedAt
            FROM orders o
            LEFT JOIN outlets ol ON o.outlet_id = ol.outlet_id
            ORDER BY o.created_at DESC, o.order_id DESC")).ToList();

        if (!orders.Any()) return orders;

        var orderIds = orders.Select(o => o.OrderId).ToList();
        var allItems = (await conn.QueryAsync<OrderItem>(@"
            SELECT oi.order_item_id AS OrderItemId, oi.order_id AS OrderId,
                   oi.pro_id AS ProId, oi.product_name AS ProductName,
                   IFNULL(p.pro_cat, '') AS ProCat,
                   oi.quantity AS Quantity,
                   IFNULL(oi.cancelled_qty, 0) AS CancelledQty,
                   oi.item_notes AS ItemNotes,
                   IFNULL(oi.item_status, 'Pending') AS ItemStatus,
                   oi.garment_type AS GarmentType,
                   IFNULL(oi.is_outsourced, 0) AS IsOutsourced,
                   oi.outsource_vendor AS OutsourceVendor,
                   oi.sent_to_factory_at AS SentToFactoryAt,
                   oi.factory_accepted_at AS FactoryAcceptedAt,
                   oi.sent_to_shop_at AS SentToShopAt
            FROM order_items oi
            LEFT JOIN products p ON oi.pro_id = p.pro_id
            WHERE oi.order_id IN @ids",
            new { ids = orderIds })).ToList();

        var itemsMap = allItems.GroupBy(i => i.OrderId)
                               .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var o in orders)
            o.Items = itemsMap.TryGetValue(o.OrderId, out var items) ? items : new();

        return orders;
    }
}

// ─────────────────────────────────────────
public class ExpenseService
{
    private readonly DbConnectionFactory _db;
    public ExpenseService(DbConnectionFactory db) => _db = db;

    public async Task<List<Expense>> GetAllAsync(DateTime? start = null, DateTime? end = null)
    {
        using var conn = _db.CreateConnection();
        var where = (start.HasValue && end.HasValue) ? "WHERE e.expense_date BETWEEN @s AND @e" : "";
        var r = await conn.QueryAsync<Expense>($@"
            SELECT e.expense_id AS ExpenseId, e.expense_type_id AS ExpenseTypeId,
                   IFNULL(et.type_name, e.expense_type) AS ExpenseType,
                   e.expense_name AS ExpenseName, e.expense_amount AS ExpenseAmount,
                   e.outlet_id AS OutletId, o.outlet_name AS OutletName,
                   e.vendor_id AS VendorId, e.expense_date AS ExpenseDate,
                   e.expense_notes AS ExpenseNotes, e.recorded_by AS RecordedBy
            FROM expenses e
            LEFT JOIN expense_types et ON e.expense_type_id=et.expense_type_id
            LEFT JOIN outlets o ON e.outlet_id=o.outlet_id
            {where}
            ORDER BY e.expense_date DESC",
            new { s = start, e = end });
        return r.ToList();
    }

    public async Task AddAsync(Expense e)
    {
        using var conn = _db.CreateConnection();
        if (e.ExpenseTypeId.HasValue)
        {
            var typeName = await conn.QueryFirstOrDefaultAsync<string>(
                "SELECT type_name FROM expense_types WHERE expense_type_id=@id",
                new { id = e.ExpenseTypeId });
            if (typeName != null) e.ExpenseType = typeName;
        }
        await conn.ExecuteAsync(@"
            INSERT INTO expenses(expense_type_id, expense_type, expense_name, expense_amount,
                outlet_id, vendor_id, expense_date, expense_notes, recorded_by)
            VALUES(@ExpenseTypeId,
                   NULLIF(@ExpenseType, ''),
                   @ExpenseName,
                   @ExpenseAmount,
                   @OutletId,
                   @VendorId,
                   @ExpenseDate,
                   NULLIF(@ExpenseNotes, ''),
                   NULLIF(@RecordedBy, ''))",
            new
            {
                e.ExpenseTypeId,
                ExpenseType  = e.ExpenseType  ?? string.Empty,
                e.ExpenseName,
                e.ExpenseAmount,
                OutletId     = e.OutletId  == 0 ? (int?)null : e.OutletId,
                VendorId     = e.VendorId  == 0 ? (int?)null : e.VendorId,
                e.ExpenseDate,
                ExpenseNotes = e.ExpenseNotes ?? string.Empty,
                RecordedBy   = e.RecordedBy   ?? string.Empty
            });
    }

    public async Task DeleteAsync(int id)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync("DELETE FROM expenses WHERE expense_id=@id", new { id });
    }
}

// ─────────────────────────────────────────
public class SupplierService
{
    private readonly DbConnectionFactory _db;
    public SupplierService(DbConnectionFactory db) => _db = db;

    public async Task<List<Vendor>> GetAllAsync()
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<Vendor>(@"
            SELECT vendor_id AS VendorId, vendor_name AS VendorName,
                   vendor_phone AS VendorPhone, vendor_address AS VendorAddress,
                   vendor_location AS VendorLocation, vendor_email AS VendorEmail,
                   vendor_category AS VendorCategory,
                   total_amount_due AS TotalAmountDue,
                   total_amount_paid AS TotalAmountPaid,
                   IFNULL(balance, 0) AS Balance,
                   last_payment_date AS LastPaymentDate, is_active AS IsActive
            FROM vendors WHERE is_active=1 ORDER BY vendor_name LIMIT 500");
        return r.ToList();
    }

    public async Task<List<Vendor>> SearchAsync(string text)
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<Vendor>(@"
            SELECT vendor_id AS VendorId, vendor_name AS VendorName,
                   vendor_phone AS VendorPhone, vendor_location AS VendorLocation,
                   total_amount_due AS TotalAmountDue, total_amount_paid AS TotalAmountPaid,
                   IFNULL(balance, 0) AS Balance, last_payment_date AS LastPaymentDate
            FROM vendors WHERE is_active=1 AND vendor_name LIKE @t",
            new { t = $"%{text}%" });
        return r.ToList();
    }

    public async Task AddAsync(Vendor v)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"
            INSERT INTO vendors(vendor_name, vendor_phone, vendor_address, vendor_location,
                vendor_email, vendor_category, total_amount_due)
            VALUES(@VendorName,
                   NULLIF(@VendorPhone, ''),
                   NULLIF(@VendorAddress, ''),
                   NULLIF(@VendorLocation, ''),
                   NULLIF(@VendorEmail, ''),
                   NULLIF(@VendorCategory, ''),
                   @TotalAmountDue)",
            new
            {
                v.VendorName,
                VendorPhone    = v.VendorPhone    ?? string.Empty,
                VendorAddress  = v.VendorAddress  ?? string.Empty,
                VendorLocation = v.VendorLocation ?? string.Empty,
                VendorEmail    = v.VendorEmail    ?? string.Empty,
                VendorCategory = v.VendorCategory ?? string.Empty,
                v.TotalAmountDue
            });
    }

    public async Task UpdateAsync(Vendor v)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"
            UPDATE vendors
            SET vendor_phone    = NULLIF(@VendorPhone, ''),
                vendor_address  = NULLIF(@VendorAddress, ''),
                vendor_location = NULLIF(@VendorLocation, ''),
                vendor_email    = NULLIF(@VendorEmail, ''),
                vendor_category = NULLIF(@VendorCategory, ''),
                total_amount_due= @TotalAmountDue
            WHERE vendor_id=@VendorId",
            new
            {
                v.VendorId,
                VendorPhone    = v.VendorPhone    ?? string.Empty,
                VendorAddress  = v.VendorAddress  ?? string.Empty,
                VendorLocation = v.VendorLocation ?? string.Empty,
                VendorEmail    = v.VendorEmail    ?? string.Empty,
                VendorCategory = v.VendorCategory ?? string.Empty,
                v.TotalAmountDue
            });
    }

    public async Task DeleteAsync(int id)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync("UPDATE vendors SET is_active=0 WHERE vendor_id=@id", new { id });
    }

    public async Task<List<VendorPayment>> GetPaymentHistoryAsync(int vendorId)
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<VendorPayment>(@"
            SELECT vp.payment_id AS PaymentId, vp.vendor_id AS VendorId,
                   v.vendor_name AS VendorName, vp.amount_paid AS AmountPaid,
                   vp.payment_date AS PaymentDate, vp.payment_method AS PaymentMethod,
                   vp.payment_notes AS PaymentNotes
            FROM vendor_payments vp
            JOIN vendors v ON vp.vendor_id=v.vendor_id
            WHERE vp.vendor_id=@id ORDER BY vp.payment_date DESC",
            new { id = vendorId });
        return r.ToList();
    }

    public async Task RecordPaymentAsync(VendorPayment p)
    {
        if (p.AmountPaid <= 0)
            throw new ArgumentException("Payment amount must be greater than zero.");
        using var conn = _db.CreateConnection();
        await conn.OpenAsync();
        using var tx = await conn.BeginTransactionAsync();
        try
        {
            await conn.ExecuteAsync(@"
                INSERT INTO vendor_payments(vendor_id, amount_paid, payment_date, payment_method, payment_notes)
                VALUES(@VendorId, @AmountPaid, @PaymentDate,
                       NULLIF(@PaymentMethod, ''),
                       NULLIF(@PaymentNotes, ''))",
                new
                {
                    p.VendorId, p.AmountPaid, p.PaymentDate,
                    PaymentMethod = p.PaymentMethod ?? string.Empty,
                    PaymentNotes  = p.PaymentNotes  ?? string.Empty
                }, tx);

            await conn.ExecuteAsync(@"
                UPDATE vendors
                SET total_amount_paid = total_amount_paid + @paid,
                    balance = GREATEST(0, total_amount_due - (total_amount_paid + @paid)),
                    last_payment_date = @date
                WHERE vendor_id = @vid",
                new { paid = p.AmountPaid, date = p.PaymentDate, vid = p.VendorId }, tx);

            await tx.CommitAsync();
        }
        catch { await tx.RollbackAsync(); throw; }
    }

    public async Task<List<VendorPurchase>> GetPurchasesAsync(int? vendorId = null)
    {
        using var conn = _db.CreateConnection();
        var where = vendorId.HasValue ? "WHERE vp.vendor_id = @vid" : "";
        var r = await conn.QueryAsync<VendorPurchase>($@"
            SELECT vp.purchase_id AS PurchaseId, vp.vendor_id AS VendorId,
                   v.vendor_name AS VendorName,
                   vp.items_description AS ItemsDescription,
                   vp.total_amount AS TotalAmount,
                   vp.amount_paid AS AmountPaid,
                   vp.payment_method AS PaymentMethod,
                   vp.purchase_date AS PurchaseDate,
                   vp.notes AS Notes, vp.recorded_by AS RecordedBy
            FROM vendor_purchases vp
            JOIN vendors v ON vp.vendor_id = v.vendor_id
            {where}
            ORDER BY vp.purchase_date DESC, vp.purchase_id DESC",
            new { vid = vendorId });
        return r.ToList();
    }

    public async Task RecordPurchaseAsync(VendorPurchase p)
    {
        using var conn = _db.CreateConnection();
        await conn.OpenAsync();
        using var tx = await conn.BeginTransactionAsync();
        try
        {
            await conn.ExecuteAsync(@"
                INSERT INTO vendor_purchases(vendor_id, items_description, total_amount, amount_paid,
                    payment_method, purchase_date, notes, recorded_by)
                VALUES(@VendorId, @ItemsDescription, @TotalAmount, @AmountPaid,
                       NULLIF(@PaymentMethod,''), @PurchaseDate,
                       NULLIF(@Notes,''), NULLIF(@RecordedBy,''))",
                new
                {
                    p.VendorId, p.ItemsDescription, p.TotalAmount, p.AmountPaid,
                    PaymentMethod = p.PaymentMethod ?? string.Empty,
                    p.PurchaseDate,
                    Notes      = p.Notes      ?? string.Empty,
                    RecordedBy = p.RecordedBy ?? string.Empty
                }, tx);

            decimal balanceToAdd = p.TotalAmount - p.AmountPaid;
            await conn.ExecuteAsync(@"
                UPDATE vendors
                SET total_amount_due  = total_amount_due + @total,
                    total_amount_paid = total_amount_paid + @paid
                WHERE vendor_id = @vid",
                new { total = p.TotalAmount, paid = p.AmountPaid, vid = p.VendorId }, tx);

            if (p.AmountPaid > 0)
            {
                await conn.ExecuteAsync(@"
                    INSERT INTO vendor_payments(vendor_id, amount_paid, payment_date, payment_method, payment_notes)
                    VALUES(@vid, @paid, @date, NULLIF(@method,''), 'Purchase payment')",
                    new { vid = p.VendorId, paid = p.AmountPaid, date = p.PurchaseDate, method = p.PaymentMethod ?? string.Empty },
                    tx);
            }
            await tx.CommitAsync();
        }
        catch { await tx.RollbackAsync(); throw; }
    }
}

// ─────────────────────────────────────────
public class PromotionService
{
    private readonly DbConnectionFactory _db;
    public PromotionService(DbConnectionFactory db) => _db = db;

    public async Task<List<Promotion>> GetAllAsync()
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<Promotion>(@"
            SELECT promo_id AS PromoId, promo_name AS PromoName,
                   discount_pct AS DiscountPct, category AS Category,
                   cat_id AS CatId, valid_from AS ValidFrom,
                   valid_to AS ValidTo, is_active AS IsActive
            FROM promotions ORDER BY promo_name");
        return r.ToList();
    }

    public async Task AddAsync(Promotion p)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"
            INSERT INTO promotions(promo_name, discount_pct, category, cat_id, valid_from, valid_to, is_active)
            VALUES(@PromoName, @DiscountPct, NULLIF(@Category,''), @CatId, @ValidFrom, @ValidTo, @IsActive)",
            new
            {
                p.PromoName, p.DiscountPct,
                Category = p.Category ?? string.Empty,
                p.CatId, p.ValidFrom, p.ValidTo, p.IsActive
            });
    }

    public async Task UpdateAsync(Promotion p)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"
            UPDATE promotions
            SET discount_pct=@DiscountPct, category=NULLIF(@Category,''),
                cat_id=@CatId, valid_from=@ValidFrom, valid_to=@ValidTo, is_active=@IsActive
            WHERE promo_id=@PromoId",
            new
            {
                p.PromoId, p.DiscountPct,
                Category = p.Category ?? string.Empty,
                p.CatId, p.ValidFrom, p.ValidTo, p.IsActive
            });
    }

    public async Task DeleteAsync(int id)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync("DELETE FROM promotions WHERE promo_id=@id", new { id });
    }
}

// ─────────────────────────────────────────
public class UserService
{
    private readonly DbConnectionFactory _db;
    public UserService(DbConnectionFactory db) => _db = db;

    public async Task<List<AppUser>> GetAllAsync()
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<AppUser>(@"
            SELECT u.user_id AS UserId, u.username AS Username,
                   u.full_name AS FullName, u.role_id AS RoleId,
                   r.role_name AS RoleName, u.outlet_id AS OutletId,
                   u.is_active AS IsActive
            FROM `user` u
            LEFT JOIN user_roles r ON u.role_id=r.role_id
            WHERE u.is_active=1 ORDER BY u.username");
        return r.ToList();
    }

    public async Task AddAsync(AppUser u)
    {
        if (string.IsNullOrWhiteSpace(u.Username))
            throw new ArgumentException("Username is required.");
        if (string.IsNullOrWhiteSpace(u.Password))
            throw new ArgumentException("Password is required.");
        using var conn = _db.CreateConnection();
        var hashedPassword = BCrypt.Net.BCrypt.HashPassword(u.Password);
        await conn.ExecuteAsync(@"
            INSERT INTO `user`(username, password, full_name, role_id, outlet_id)
            VALUES(@Username, @Password, NULLIF(@FullName,''), @RoleId, @OutletId)",
            new
            {
                u.Username, Password = hashedPassword,
                FullName = u.FullName ?? string.Empty,
                RoleId   = u.RoleId  == 0 ? (int?)null : u.RoleId,
                OutletId = u.OutletId == 0 ? (int?)null : u.OutletId
            });
    }

    public async Task UpdateAsync(AppUser u)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"
            UPDATE `user`
            SET full_name=NULLIF(@FullName,''), role_id=@RoleId, outlet_id=@OutletId
            WHERE user_id=@UserId",
            new
            {
                u.UserId,
                FullName = u.FullName ?? string.Empty,
                RoleId   = u.RoleId  == 0 ? (int?)null : u.RoleId,
                OutletId = u.OutletId == 0 ? (int?)null : u.OutletId
            });
    }

    public async Task UpdatePasswordAsync(int userId, string newPassword)
    {
        using var conn = _db.CreateConnection();
        var hashed = BCrypt.Net.BCrypt.HashPassword(newPassword);
        await conn.ExecuteAsync("UPDATE `user` SET password=@p WHERE user_id=@id",
            new { p = hashed, id = userId });
    }

    public async Task DeleteAsync(int id)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync("UPDATE `user` SET is_active=0 WHERE user_id=@id", new { id });
    }

    public async Task<Dictionary<int, HashSet<string>>> GetRolePagesAsync()
    {
        using var conn = _db.CreateConnection();
        var roles = await conn.QueryAsync<dynamic>("SELECT role_id, IFNULL(allowed_pages,'') AS allowed_pages FROM user_roles");
        var result = new Dictionary<int, HashSet<string>>();
        foreach (var r in roles)
        {
            int id = (int)r.role_id;
            string pages = (string)(r.allowed_pages ?? "");
            result[id] = string.IsNullOrWhiteSpace(pages)
                ? new HashSet<string>()
                : new HashSet<string>(pages.Split(',', System.StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()));
        }
        return result;
    }

    public async Task SaveRolePagesAsync(int roleId, string pages)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync("UPDATE user_roles SET allowed_pages = NULLIF(@p,'') WHERE role_id = @id",
            new { p = pages, id = roleId });
    }
}

// ─────────────────────────────────────────
public class MeasurementService
{
    private readonly DbConnectionFactory _db;
    public MeasurementService(DbConnectionFactory db) => _db = db;

    public async Task<MeasurementDashboardStats> GetDashboardStatsAsync()
    {
        using var conn = _db.CreateConnection();
        return await conn.QuerySingleAsync<MeasurementDashboardStats>(@"
            SELECT
              (SELECT COUNT(DISTINCT customerid) FROM (
                SELECT customerid FROM shirt UNION
                SELECT customerid FROM pant UNION
                SELECT customerid FROM waistcoat UNION
                SELECT customerid FROM shalwar_kameez UNION
                SELECT customerid FROM coat UNION
                SELECT customerid FROM suit_2piece
              ) t) AS TotalCustomers,
              (SELECT COUNT(*) FROM shirt) +
              (SELECT COUNT(*) FROM pant) +
              (SELECT COUNT(*) FROM waistcoat) +
              (SELECT COUNT(*) FROM shalwar_kameez) +
              (SELECT COUNT(*) FROM coat) +
              (SELECT COUNT(*) FROM suit_2piece) AS TotalSizes,
              (SELECT COUNT(*) FROM measurement_scans) AS TotalFiles,
              ((SELECT COUNT(*) FROM shirt) > 0) +
              ((SELECT COUNT(*) FROM pant) > 0) +
              ((SELECT COUNT(*) FROM waistcoat) > 0) +
              ((SELECT COUNT(*) FROM shalwar_kameez) > 0) +
              ((SELECT COUNT(*) FROM coat) > 0) +
              ((SELECT COUNT(*) FROM suit_2piece) > 0) AS ArticleTypes");
    }

    public async Task<ShirtMeasurement?> GetShirtAsync(int customerId)
    {
        using var conn = _db.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<ShirtMeasurement>(@"
            SELECT id AS Id, customerid AS CustomerId, length AS Length, chest AS Chest,
                   waist AS Waist, hips AS Hips, shoulder AS Shoulder, sleeve AS Sleeve,
                   collar AS Collar, cuff AS Cuff, bicep AS Bicep, forearm AS Forearm,
                   comments AS Comments
            FROM shirt WHERE customerid=@id", new { id = customerId });
    }

    public async Task SaveShirtAsync(ShirtMeasurement m)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"INSERT INTO shirt(customerid,length,chest,waist,hips,shoulder,sleeve,collar,cuff,bicep,forearm,comments)
            VALUES(@CustomerId,NULLIF(@Length,''),NULLIF(@Chest,''),NULLIF(@Waist,''),
            NULLIF(@Hips,''),NULLIF(@Shoulder,''),NULLIF(@Sleeve,''),
            NULLIF(@Collar,''),NULLIF(@Cuff,''),NULLIF(@Bicep,''),NULLIF(@Forearm,''),NULLIF(@Comments,''))
            ON DUPLICATE KEY UPDATE
            length=VALUES(length),chest=VALUES(chest),waist=VALUES(waist),
            hips=VALUES(hips),shoulder=VALUES(shoulder),sleeve=VALUES(sleeve),
            collar=VALUES(collar),cuff=VALUES(cuff),bicep=VALUES(bicep),forearm=VALUES(forearm),
            comments=VALUES(comments)", Safe(m));
    }

    public async Task<PantMeasurement?> GetPantAsync(int customerId)
    {
        using var conn = _db.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<PantMeasurement>(@"
            SELECT id AS Id, customerid AS CustomerId, waist AS Waist, hips AS Hips,
                   f_length AS FLength, inner_length AS InnerLength, k_balance AS KBalance,
                   bottom AS Bottom, thigh AS Thigh, fly AS Fly, b_fly AS BFly,
                   seat AS Seat, comments AS Comments
            FROM pant WHERE customerid=@id", new { id = customerId });
    }

    public async Task SavePantAsync(PantMeasurement m)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"INSERT INTO pant(customerid,waist,hips,f_length,inner_length,k_balance,bottom,thigh,fly,b_fly,seat,comments)
            VALUES(@CustomerId,NULLIF(@Waist,''),NULLIF(@Hips,''),NULLIF(@FLength,''),
            NULLIF(@InnerLength,''),NULLIF(@KBalance,''),NULLIF(@Bottom,''),
            NULLIF(@Thigh,''),NULLIF(@Fly,''),NULLIF(@BFly,''),NULLIF(@Seat,''),NULLIF(@Comments,''))
            ON DUPLICATE KEY UPDATE
            waist=VALUES(waist),hips=VALUES(hips),f_length=VALUES(f_length),
            inner_length=VALUES(inner_length),k_balance=VALUES(k_balance),
            bottom=VALUES(bottom),thigh=VALUES(thigh),fly=VALUES(fly),
            b_fly=VALUES(b_fly),seat=VALUES(seat),comments=VALUES(comments)", Safe(m));
    }

    public async Task<WaistcoatMeasurement?> GetWaistcoatAsync(int customerId)
    {
        using var conn = _db.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<WaistcoatMeasurement>(@"
            SELECT id AS Id, customerid AS CustomerId, length AS Length, chest AS Chest,
                   waist AS Waist, hips AS Hips, shoulder AS Shoulder,
                   cross_back AS CrossBack, armhole AS Armhole, comments AS Comments
            FROM waistcoat WHERE customerid=@id", new { id = customerId });
    }

    public async Task SaveWaistcoatAsync(WaistcoatMeasurement m)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"INSERT INTO waistcoat(customerid,length,chest,waist,hips,shoulder,cross_back,armhole,comments)
            VALUES(@CustomerId,NULLIF(@Length,''),NULLIF(@Chest,''),NULLIF(@Waist,''),
            NULLIF(@Hips,''),NULLIF(@Shoulder,''),NULLIF(@CrossBack,''),
            NULLIF(@Armhole,''),NULLIF(@Comments,''))
            ON DUPLICATE KEY UPDATE
            length=VALUES(length),chest=VALUES(chest),waist=VALUES(waist),
            hips=VALUES(hips),shoulder=VALUES(shoulder),
            cross_back=VALUES(cross_back),armhole=VALUES(armhole),comments=VALUES(comments)", Safe(m));
    }

    public async Task<ShalwarKameezMeasurement?> GetShalwarKameezAsync(int customerId)
    {
        using var conn = _db.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<ShalwarKameezMeasurement>(@"
            SELECT id AS Id, customerid AS CustomerId,
                   k_length AS KLength, k_chest AS KChest, k_waist AS KWaist, k_hips AS KHips,
                   k_shoulder AS KShoulder, k_sleeve AS KSleeve, k_collar AS KCollar, k_daman AS KDaman,
                   s_length AS SLength, s_waist AS SWaist, s_hips AS SHips,
                   s_bottom AS SBottom, s_thigh AS SThigh, comments AS Comments
            FROM shalwar_kameez WHERE customerid=@id", new { id = customerId });
    }

    public async Task SaveShalwarKameezAsync(ShalwarKameezMeasurement m)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"INSERT INTO shalwar_kameez(customerid,k_length,k_chest,k_waist,k_hips,k_shoulder,k_sleeve,k_collar,k_daman,s_length,s_waist,s_hips,s_bottom,s_thigh,comments)
            VALUES(@CustomerId,NULLIF(@KLength,''),NULLIF(@KChest,''),NULLIF(@KWaist,''),NULLIF(@KHips,''),
            NULLIF(@KShoulder,''),NULLIF(@KSleeve,''),NULLIF(@KCollar,''),NULLIF(@KDaman,''),
            NULLIF(@SLength,''),NULLIF(@SWaist,''),NULLIF(@SHips,''),NULLIF(@SBottom,''),NULLIF(@SThigh,''),NULLIF(@Comments,''))
            ON DUPLICATE KEY UPDATE
            k_length=VALUES(k_length),k_chest=VALUES(k_chest),k_waist=VALUES(k_waist),
            k_hips=VALUES(k_hips),k_shoulder=VALUES(k_shoulder),k_sleeve=VALUES(k_sleeve),
            k_collar=VALUES(k_collar),k_daman=VALUES(k_daman),
            s_length=VALUES(s_length),s_waist=VALUES(s_waist),s_hips=VALUES(s_hips),
            s_bottom=VALUES(s_bottom),s_thigh=VALUES(s_thigh),comments=VALUES(comments)", Safe(m));
    }

    public async Task<CoatMeasurement?> GetCoatAsync(int customerId, string type)
    {
        using var conn = _db.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<CoatMeasurement>(@"
            SELECT id AS Id, customerid AS CustomerId, coat_type AS CoatType,
                   length AS Length, chest AS Chest, waist AS Waist, hips AS Hips,
                   shoulder AS Shoulder, sleeve AS Sleeve, back_length AS BackLength,
                   cross_back AS CrossBack, armhole AS Armhole, collar AS Collar,
                   lapel AS Lapel, comments AS Comments
            FROM coat WHERE customerid=@id AND coat_type=@type",
            new { id = customerId, type });
    }

    public async Task SaveCoatAsync(CoatMeasurement m)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"INSERT INTO coat(customerid,coat_type,length,chest,waist,hips,shoulder,sleeve,back_length,cross_back,armhole,collar,lapel,comments)
            VALUES(@CustomerId,@CoatType,NULLIF(@Length,''),NULLIF(@Chest,''),NULLIF(@Waist,''),
            NULLIF(@Hips,''),NULLIF(@Shoulder,''),NULLIF(@Sleeve,''),NULLIF(@BackLength,''),
            NULLIF(@CrossBack,''),NULLIF(@Armhole,''),NULLIF(@Collar,''),NULLIF(@Lapel,''),NULLIF(@Comments,''))
            ON DUPLICATE KEY UPDATE
            length=VALUES(length),chest=VALUES(chest),waist=VALUES(waist),
            hips=VALUES(hips),shoulder=VALUES(shoulder),sleeve=VALUES(sleeve),
            back_length=VALUES(back_length),cross_back=VALUES(cross_back),
            armhole=VALUES(armhole),collar=VALUES(collar),lapel=VALUES(lapel),
            comments=VALUES(comments)", Safe(m));
    }

    public async Task<Suit2PieceMeasurement?> GetSuit2PieceAsync(int customerId)
    {
        using var conn = _db.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<Suit2PieceMeasurement>(@"
            SELECT id AS Id, customerid AS CustomerId,
                   j_length AS JLength, j_chest AS JChest, j_waist AS JWaist, j_hips AS JHips,
                   j_shoulder AS JShoulder, j_sleeve AS JSleeve, j_back_length AS JBackLength,
                   j_cross_back AS JCrossBack, t_waist AS TWaist, t_hips AS THips,
                   t_length AS TLength, t_inner_length AS TInnerLength,
                   t_thigh AS TThigh, t_bottom AS TBottom, comments AS Comments
            FROM suit_2piece WHERE customerid=@id", new { id = customerId });
    }

    public async Task SaveSuit2PieceAsync(Suit2PieceMeasurement m)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"INSERT INTO suit_2piece(customerid,j_length,j_chest,j_waist,j_hips,j_shoulder,j_sleeve,j_back_length,j_cross_back,t_waist,t_hips,t_length,t_inner_length,t_thigh,t_bottom,comments)
            VALUES(@CustomerId,NULLIF(@JLength,''),NULLIF(@JChest,''),NULLIF(@JWaist,''),NULLIF(@JHips,''),
            NULLIF(@JShoulder,''),NULLIF(@JSleeve,''),NULLIF(@JBackLength,''),NULLIF(@JCrossBack,''),
            NULLIF(@TWaist,''),NULLIF(@THips,''),NULLIF(@TLength,''),NULLIF(@TInnerLength,''),
            NULLIF(@TThigh,''),NULLIF(@TBottom,''),NULLIF(@Comments,''))
            ON DUPLICATE KEY UPDATE
            j_length=VALUES(j_length),j_chest=VALUES(j_chest),j_waist=VALUES(j_waist),
            j_hips=VALUES(j_hips),j_shoulder=VALUES(j_shoulder),j_sleeve=VALUES(j_sleeve),
            j_back_length=VALUES(j_back_length),j_cross_back=VALUES(j_cross_back),
            t_waist=VALUES(t_waist),t_hips=VALUES(t_hips),t_length=VALUES(t_length),
            t_inner_length=VALUES(t_inner_length),t_thigh=VALUES(t_thigh),
            t_bottom=VALUES(t_bottom),comments=VALUES(comments)", Safe(m));
    }

    static object Safe<T>(T obj)
    {
        var dict = new Dictionary<string, object?>();
        foreach (var prop in typeof(T).GetProperties())
        {
            var val = prop.GetValue(obj);
            if (val is string s)
            {
                if (prop.Name is "Comments" or "CoatType")
                {
                    s = s?.Trim() ?? string.Empty;
                    if (s.Length > 500) s = s[..500];
                }
                else if (prop.Name != "CustomerId")
                {
                    s = SanitizeMeasurement(s);
                }
                dict[prop.Name] = s;
            }
            else
            {
                dict[prop.Name] = val;
            }
        }
        return dict;
    }

    static string SanitizeMeasurement(string? val)
    {
        if (string.IsNullOrWhiteSpace(val)) return string.Empty;
        val = val.Trim();
        val = System.Text.RegularExpressions.Regex.Replace(val, @"[^\d\.\/\s]", "");
        return val.Length > 10 ? val[..10] : val;
    }

    // ── Scanned size-form documents (one per customer + garment type) ──

    public async Task<bool> HasScanAsync(int customerId, string garmentType)
    {
        using var conn = _db.CreateConnection();
        var count = await conn.QuerySingleAsync<int>(
            "SELECT COUNT(*) FROM measurement_scans WHERE customerid=@id AND garment_type=@g",
            new { id = customerId, g = garmentType });
        return count > 0;
    }

    public async Task<MeasurementScan?> GetScanAsync(int customerId, string garmentType)
    {
        using var conn = _db.CreateConnection();
        return await conn.QueryFirstOrDefaultAsync<MeasurementScan>(@"
            SELECT scan_id AS ScanId, customerid AS CustomerId, garment_type AS GarmentType,
                   file_name AS FileName, content_type AS ContentType,
                   file_data AS FileData, uploaded_at AS UploadedAt
            FROM measurement_scans WHERE customerid=@id AND garment_type=@g",
            new { id = customerId, g = garmentType });
    }

    static readonly HashSet<string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
        { "image/jpeg", "image/png", "image/webp", "application/pdf" };

    static readonly HashSet<string> AllowedGarmentTypes = new(StringComparer.OrdinalIgnoreCase)
        { "Shirt", "Pant", "Waistcoat", "Shalwar Kameez", "Coat / Sherwani", "2-Piece Suit" };

    public async Task SaveScanAsync(int customerId, string garmentType, string? fileName, string contentType, byte[] data)
    {
        if (customerId <= 0)
            throw new ArgumentException("Invalid customer.");
        if (!AllowedGarmentTypes.Contains(garmentType))
            throw new ArgumentException("Invalid garment type.");
        if (!AllowedContentTypes.Contains(contentType))
            throw new ArgumentException("Only JPEG, PNG, WebP, and PDF files are allowed.");
        if (data.Length > 8 * 1024 * 1024)
            throw new ArgumentException("File too large. Maximum 8 MB.");
        if (data.Length == 0)
            throw new ArgumentException("File is empty.");

        if (!string.IsNullOrEmpty(fileName))
        {
            fileName = Path.GetFileName(fileName);
            if (fileName.Length > 255) fileName = fileName[..255];
        }

        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"
            INSERT INTO measurement_scans(customerid, garment_type, file_name, content_type, file_data)
            VALUES(@CustomerId, @GarmentType, @FileName, @ContentType, @FileData)
            ON DUPLICATE KEY UPDATE
            file_name=VALUES(file_name), content_type=VALUES(content_type),
            file_data=VALUES(file_data), uploaded_at=NOW()",
            new { CustomerId = customerId, GarmentType = garmentType, FileName = fileName ?? (object)DBNull.Value, ContentType = contentType, FileData = data });
    }

    public async Task DeleteScanAsync(int customerId, string garmentType)
    {
        if (customerId <= 0)
            throw new ArgumentException("Invalid customer.");
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(
            "DELETE FROM measurement_scans WHERE customerid=@id AND garment_type=@g",
            new { id = customerId, g = garmentType });
    }
}

// ─────────────────────────────────────────
public class DashboardService
{
    private readonly DbConnectionFactory _db;
    public DashboardService(DbConnectionFactory db) => _db = db;

    public async Task<DashboardStats> GetStatsAsync()
    {
        using var conn = _db.CreateConnection();
        var today = DateTime.Today;
        return new DashboardStats
        {
            TotalSales    = await conn.QuerySingleAsync<decimal>("SELECT IFNULL(SUM(total_amount),0) FROM invoices WHERE is_void=0"),
            TotalProfit   = await conn.QuerySingleAsync<decimal>("SELECT IFNULL(SUM((ii.unit_price - ii.product_cost) * ii.quantity),0) FROM invoice_items ii JOIN invoices i ON ii.invoice_id=i.invoice_id WHERE i.is_void=0"),
            TotalCustomers= await conn.QuerySingleAsync<int>("SELECT COUNT(*) FROM customer WHERE is_active=1"),
            PendingOrdersCount = await conn.QuerySingleAsync<int>("SELECT COUNT(*) FROM orders WHERE order_status NOT IN ('Delivered','Cancelled') AND (delivery_date IS NULL OR DATEDIFF(delivery_date,CURDATE())<=7)"),
            LowStockCount = await conn.QuerySingleAsync<int>("SELECT COUNT(*) FROM stocks WHERE (quantity_in - quantity_sold) <= reorder_level"),
            TotalOutstandingFromCustomers = await conn.QuerySingleAsync<decimal>("SELECT IFNULL(SUM(balance),0) FROM invoices WHERE balance>0 AND is_void=0"),
            TotalOutstandingToVendors     = await conn.QuerySingleAsync<decimal>("SELECT IFNULL(SUM(total_amount_due - total_amount_paid),0) FROM vendors WHERE (total_amount_due - total_amount_paid)>0 AND is_active=1"),
            TodayInvoices = await conn.QuerySingleAsync<int>("SELECT COUNT(*) FROM invoices WHERE invoice_date=@t AND is_void=0", new { t = today }),
            TodaySales    = await conn.QuerySingleAsync<decimal>("SELECT IFNULL(SUM(total_amount),0) FROM invoices WHERE invoice_date=@t AND is_void=0", new { t = today })
        };
    }

    public async Task<List<DailySales>> GetMonthlySalesAsync(int month, int year)
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<DailySales>(@"
            SELECT DATE(i.invoice_date) AS SaleDate,
                   DAY(i.invoice_date) AS SaleDay,
                   COUNT(*) AS TotalInvoices,
                   IFNULL(SUM(sub.units), 0) AS TotalUnits,
                   IFNULL(SUM(i.total_amount), 0) AS GrossRevenue,
                   IFNULL(SUM(sub.item_profit), 0) AS GrossProfit,
                   IFNULL(SUM(i.discount_amount), 0) AS TotalDiscounts
            FROM invoices i
            LEFT JOIN (
                SELECT invoice_id,
                       SUM(quantity) AS units,
                       SUM((unit_price - product_cost) * quantity) AS item_profit
                FROM invoice_items
                GROUP BY invoice_id
            ) sub ON i.invoice_id = sub.invoice_id
            WHERE MONTH(i.invoice_date)=@m AND YEAR(i.invoice_date)=@y AND i.is_void=0
            GROUP BY DATE(i.invoice_date), DAY(i.invoice_date)
            ORDER BY SaleDate",
            new { m = month, y = year });
        return r.ToList();
    }

    public async Task<List<DailyExpenseDetail>> GetMonthlyExpensesAsync(int month, int year)
    {
        using var conn = _db.CreateConnection();
        return (await conn.QueryAsync<DailyExpenseDetail>(@"
            SELECT DAY(expense_date) AS Day,
                   SUM(expense_amount) AS TotalAmount,
                   GROUP_CONCAT(CONCAT(IFNULL(et.type_name, e.expense_type), ': Rs. ', FORMAT(e.expense_amount,0)) SEPARATOR ' | ') AS Breakdown
            FROM expenses e
            LEFT JOIN expense_types et ON e.expense_type_id=et.expense_type_id
            WHERE MONTH(expense_date)=@m AND YEAR(expense_date)=@y
            GROUP BY DAY(expense_date)",
            new { m = month, y = year })).AsList();
    }

    public async Task<List<TopProduct>> GetTopProductsAsync(int topN = 5)
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<TopProduct>($@"
            SELECT ii.product_name AS ProductName,
                   IFNULL(p.pro_cat,'—') AS Category,
                   SUM(ii.quantity) AS TotalSold,
                   SUM(ii.unit_price * ii.quantity) AS TotalRevenue,
                   SUM((ii.unit_price - ii.product_cost) * ii.quantity) AS TotalProfit
            FROM invoice_items ii
            JOIN invoices i ON ii.invoice_id = i.invoice_id
            LEFT JOIN products p ON ii.pro_id = p.pro_id
            WHERE i.is_void=0
            GROUP BY ii.product_name, p.pro_cat
            ORDER BY TotalSold DESC
            LIMIT @n", new { n = topN });
        return r.ToList();
    }

}

public class ReportService
{
    private readonly DbConnectionFactory _db;
    public ReportService(DbConnectionFactory db) => _db = db;

    // Get today's sales and cash summary (without double counting)
    public async Task<(decimal TotalSales, decimal TotalCashReceived, int InvoiceCount)> GetTodaySummaryAsync()
    {
        using var conn = _db.CreateConnection();
        
        // Get today's invoices
        var invoices = (await conn.QueryAsync<Invoice>(@"
            SELECT i.invoice_id AS InvoiceId, i.total_amount AS TotalAmount,
                   i.amount_payed AS AmountPayed
            FROM invoices i
            WHERE DATE(i.invoice_date) = CURDATE() AND i.is_void = 0
            ORDER BY i.invoice_id",
            new { })).ToList();

        decimal totalSales = invoices.Sum(x => x.TotalAmount);
        int invoiceCount = invoices.Count;

        // Get all payments for today
        var allPayments = (await conn.QueryAsync<CustomerPayment>(@"
            SELECT cp.cp_id AS CpId, cp.invoice_id AS InvoiceId,
                   cp.amount_received AS AmountReceived
            FROM customer_payments cp
            WHERE DATE(cp.payment_date) = CURDATE()",
            new { })).ToList();

        // FIXED: Filter out payments already counted in invoice AmountPayed
        var invoiceIds = invoices.Select(i => i.InvoiceId).ToHashSet();
        var additionalPayments = allPayments
            .Where(p => !p.InvoiceId.HasValue || !invoiceIds.Contains(p.InvoiceId.Value))
            .Sum(x => x.AmountReceived);

        decimal totalCashReceived = invoices.Sum(x => x.AmountPayed) + additionalPayments;

        return (totalSales, totalCashReceived, invoiceCount);
    }
    public async Task<DailyReportData> GetReportAsync(DateTime start, DateTime end)
    {
        using var conn = _db.CreateConnection();

        var invoices = (await conn.QueryAsync<Invoice>(@"
            SELECT i.invoice_id AS InvoiceId, i.customerid AS CustomerId,
                   i.customername AS CustomerName, o.outlet_name AS OutletName,
                   i.payment_type AS PaymentType, i.subtotal AS Subtotal,
                   i.discount_amount AS DiscountAmount, i.total_amount AS TotalAmount,
                   i.amount_payed AS AmountPayed, i.balance AS Balance,
                   i.invoice_date AS InvoiceDate, i.is_void AS IsVoid,
                   (SELECT COUNT(*) FROM invoice_items ii WHERE ii.invoice_id=i.invoice_id) AS ItemCount
            FROM invoices i
            LEFT JOIN outlets o ON i.outlet_id = o.outlet_id
            WHERE i.invoice_date BETWEEN @s AND @e AND i.is_void = 0
            ORDER BY i.invoice_date, i.invoice_id",
            new { s = start, e = end })).ToList();

        var orders = (await conn.QueryAsync<Order>(@"
            SELECT o.order_id AS OrderId, o.book_no AS BookNo, o.customerid AS CustomerId,
                   o.customername AS CustomerName, ol.outlet_name AS OutletName,
                   o.order_status AS OrderStatus, o.trial_date AS TrialDate,
                   o.delivery_date AS DeliveryDate, o.order_notes AS OrderNotes,
                   o.created_at AS CreatedAt
            FROM orders o
            LEFT JOIN outlets ol ON o.outlet_id = ol.outlet_id
            WHERE DATE(o.created_at) BETWEEN @s AND @e
            ORDER BY o.created_at",
            new { s = start, e = end })).ToList();

        var expenses = (await conn.QueryAsync<Expense>(@"
            SELECT e.expense_id AS ExpenseId, e.expense_type_id AS ExpenseTypeId,
                   IFNULL(et.type_name, e.expense_type) AS ExpenseType,
                   e.expense_name AS ExpenseName, e.expense_amount AS ExpenseAmount,
                   o.outlet_name AS OutletName, e.expense_date AS ExpenseDate,
                   e.expense_notes AS ExpenseNotes
            FROM expenses e
            LEFT JOIN expense_types et ON e.expense_type_id = et.expense_type_id
            LEFT JOIN outlets o ON e.outlet_id = o.outlet_id
            WHERE e.expense_date BETWEEN @s AND @e
            ORDER BY e.expense_date",
            new { s = start, e = end })).ToList();

        var allPayments = (await conn.QueryAsync<CustomerPayment>(@"
            SELECT cp.cp_id AS CpId, cp.customerid AS CustomerId,
                   c.customername AS CustomerName, cp.invoice_id AS InvoiceId,
                   cp.amount_received AS AmountReceived, cp.payment_date AS PaymentDate,
                   cp.payment_method AS PaymentMethod, cp.payment_notes AS PaymentNotes
            FROM customer_payments cp
            JOIN customer c ON cp.customerid = c.customerid
            WHERE cp.payment_date BETWEEN @s AND @e
            ORDER BY cp.payment_date",
            new { s = start, e = end })).ToList();

        // FIXED: Filter out payments that are already counted in invoice AmountPayed
        // This prevents double-counting in the report
        var invoiceIds = invoices.Select(i => i.InvoiceId).ToHashSet();
        var payments = allPayments
            .Where(p => !p.InvoiceId.HasValue || !invoiceIds.Contains(p.InvoiceId.Value))
            .ToList();

        // Fetch all invoice line items for the period in a single query
        Dictionary<int, List<InvoiceItem>> invoiceItems = new();
        if (invoices.Count > 0)
        {
            var ids = invoices.Select(i => i.InvoiceId).ToList();
            var allItems = (await conn.QueryAsync<InvoiceItem>(@"
                SELECT item_id AS ItemId, invoice_id AS InvoiceId,
                       pro_id AS ProId, product_name AS ProductName,
                       unit_price AS UnitPrice, quantity AS Quantity,
                       (unit_price * quantity) AS LineTotal,
                       ((unit_price - product_cost) * quantity) AS LineProfit,
                       item_notes AS ItemNotes
                FROM invoice_items
                WHERE invoice_id IN @ids
                ORDER BY invoice_id, item_id",
                new { ids })).ToList();

            invoiceItems = allItems
                .GroupBy(x => x.InvoiceId)
                .ToDictionary(g => g.Key, g => g.ToList());
        }

        // Fetch all order items for the period
        Dictionary<int, List<OrderItem>> orderItems = new();
        if (orders.Count > 0)
        {
            var oids = orders.Select(o => o.OrderId).ToList();
            var allOrderItems = (await conn.QueryAsync<OrderItem>(@"
                SELECT oi.order_item_id AS OrderItemId, oi.order_id AS OrderId,
                       oi.pro_id AS ProId, oi.product_name AS ProductName,
                       IFNULL(p.pro_cat, '') AS ProCat,
                       oi.quantity AS Quantity, oi.item_notes AS ItemNotes
                FROM order_items oi
                LEFT JOIN products p ON oi.pro_id = p.pro_id
                WHERE oi.order_id IN @ids
                ORDER BY oi.order_id, oi.order_item_id",
                new { ids = oids })).ToList();

            orderItems = allOrderItems
                .GroupBy(x => x.OrderId)
                .ToDictionary(g => g.Key, g => g.ToList());

             // Also hydrate Items on each Order so HasUnstitched works
            foreach (var o in orders)
                o.Items = orderItems.TryGetValue(o.OrderId, out var oi) ? oi : new();
        }

        // ╔════════════════════════════════════════════════════════════════════════╗
        // ║ CALCULATE ALL KPIs AND METRICS FOR FINANCE REPORTING                 ║
        // ╚════════════════════════════════════════════════════════════════════════╝
        
        // Recovery invoices (payment-only, zero line items) are real cash movements
        // but not product sales — they must not inflate Total Sales / profit / averages.
        var salesInvoices = invoices.Where(x => x.InvoiceType == "Sale").ToList();

        decimal totalSales = salesInvoices.Sum(x => x.TotalAmount);
        decimal totalExpenses = expenses.Sum(x => x.ExpenseAmount);

        // Cash received legitimately includes recovery payments — they're real money in
        decimal totalCashReceived = invoices.Sum(x => x.AmountPayed);
        decimal totalOutstanding = invoices.Sum(x => x.Balance);
        decimal netProfit = totalSales - totalExpenses;

        // Calculate KPIs
        decimal cashCollectionRate = totalSales > 0 ? (totalCashReceived / totalSales) * 100 : 0;
        decimal outstandingPercentage = totalSales > 0 ? (totalOutstanding / totalSales) * 100 : 0;
        decimal averageInvoiceValue = salesInvoices.Count > 0 ? totalSales / salesInvoices.Count : 0;
        decimal expensePercentage = totalSales > 0 ? (totalExpenses / totalSales) * 100 : 0;

        // Invoice Status Breakdown — sales invoices only (recovery invoices always
        // show balance=0/amount_payed>0, which would otherwise inflate "Fully Paid")
        int fullyPaidCount = salesInvoices.Count(x => x.Balance == 0 && x.AmountPayed > 0);
        int creditCount = salesInvoices.Count(x => x.Balance > 0 && x.AmountPayed == 0);
        int partiallyPaidCount = salesInvoices.Count(x => x.Balance > 0 && x.AmountPayed > 0);
        decimal creditAmount = salesInvoices.Where(x => x.AmountPayed == 0).Sum(x => x.TotalAmount);
        decimal partiallyPaidAmount = salesInvoices.Where(x => x.AmountPayed > 0 && x.Balance > 0).Sum(x => x.AmountPayed);
        decimal partiallyPaidOutstanding = salesInvoices.Where(x => x.AmountPayed > 0 && x.Balance > 0).Sum(x => x.Balance);

        // Payment Method Breakdown — this is "cash received by method", so recovery
        // payments correctly stay included here (all invoices, not just sales)
        var paymentsByMethod = invoices
            .GroupBy(x => x.PaymentType)
            .Where(g => g.Sum(x => x.AmountPayed) > 0)
            .ToDictionary(g => g.Key ?? "Unknown", g => g.Sum(x => x.AmountPayed));

        // Top Customers by Sales — sales invoices only (a recovery payment isn't a sale)
        var topCustomers = salesInvoices
            .Where(x => !string.IsNullOrEmpty(x.CustomerName) && x.CustomerName != "Walk-In Customer")
            .GroupBy(x => x.CustomerName)
            .Select(g => (CustomerName: g.Key, Sales: g.Sum(x => x.TotalAmount), Outstanding: g.Sum(x => x.Balance)))
            .OrderByDescending(x => x.Sales)
            .Take(5)
            .ToList();
        
        // Top Outstanding Customers
        var topOutstandingCustomers = invoices
            .Where(x => !string.IsNullOrEmpty(x.CustomerName) && x.CustomerName != "Walk-In Customer" && x.Balance > 0)
            .GroupBy(x => x.CustomerName)
            .Select(g => (CustomerName: g.Key, Outstanding: g.Sum(x => x.Balance)))
            .OrderByDescending(x => x.Outstanding)
            .Take(5)
            .ToList();
        
        // Expense Breakdown by Type
        var expensesByType = expenses
            .GroupBy(x => x.ExpenseType ?? "Other")
            .ToDictionary(g => g.Key, g => g.Sum(x => x.ExpenseAmount));

        return new DailyReportData
        {
            StartDate             = start,
            EndDate               = end,
            Invoices              = invoices,
            Orders                = orders,
            Expenses              = expenses,
            Payments              = payments,
            InvoiceItems          = invoiceItems,
            OrderItems            = orderItems,
            TotalSales            = totalSales,
            TotalCashReceived     = totalCashReceived,
            TotalOutstanding      = totalOutstanding,
            TotalExpenses         = totalExpenses,
            TotalPaymentsReceived = totalCashReceived + payments.Sum(x => x.AmountReceived),
            NetProfit             = netProfit,
            
            // KPI Metrics
            CashCollectionRate    = Math.Round(cashCollectionRate, 2),
            OutstandingPercentage = Math.Round(outstandingPercentage, 2),
            AverageInvoiceValue   = Math.Round(averageInvoiceValue, 2),
            ExpensePercentage     = Math.Round(expensePercentage, 2),
            
            // Invoice Status Breakdown
            FullyPaidInvoiceCount = fullyPaidCount,
            CreditInvoiceCount    = creditCount,
            PartiallyPaidInvoiceCount = partiallyPaidCount,
            CreditAmount          = creditAmount,
            PartiallyPaidAmount   = partiallyPaidAmount,
            PartiallyPaidOutstanding = partiallyPaidOutstanding,
            
            // Payment Method & Customer Analysis
            PaymentsByMethod      = paymentsByMethod,
            TopCustomers          = topCustomers,
            TopOutstandingCustomers = topOutstandingCustomers,
            ExpensesByType        = expensesByType
        };
    }
}
