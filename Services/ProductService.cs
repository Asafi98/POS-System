using Dapper;
using HusnaPOS.Data;
using HusnaPOS.Models;

namespace HusnaPOS.Services;

public class ProductService
{
    private readonly DbConnectionFactory _db;
    public ProductService(DbConnectionFactory db) => _db = db;

    public async Task<List<Product>> GetAllAsync()
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<Product>(@"
            SELECT pro_id AS ProId, pro_name AS ProName, pro_price AS ProPrice,
                   pro_cost AS ProCost, pro_cat AS ProCat, cat_id AS CatId,
                   pro_barcode AS ProBarcode, pro_description AS ProDescription,
                   garment_type AS GarmentType,
                   IFNULL(profit_margin, 0) AS ProfitMargin, is_active AS IsActive
            FROM products WHERE is_active=1 ORDER BY pro_name");
        return r.ToList();
    }

    public async Task<List<Product>> SearchAsync(string text)
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<Product>(@"
            SELECT pro_id AS ProId, pro_name AS ProName, pro_price AS ProPrice,
                   pro_cost AS ProCost, pro_cat AS ProCat, cat_id AS CatId,
                   pro_barcode AS ProBarcode, garment_type AS GarmentType,
                   IFNULL(profit_margin, 0) AS ProfitMargin, is_active AS IsActive
            FROM products
            WHERE is_active=1 AND (pro_name LIKE @t OR pro_barcode LIKE @b OR pro_cat LIKE @t)
            LIMIT 50",
            new { t = $"%{text}%", b = text });
        return r.ToList();
    }

    public async Task AddAsync(Product p)
    {
        if (string.IsNullOrWhiteSpace(p.ProName))
            throw new ArgumentException("Product name is required.");
        if (p.ProPrice < 0) throw new ArgumentException("Selling price cannot be negative.");
        if (p.ProCost < 0)  throw new ArgumentException("Cost price cannot be negative.");
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"
            INSERT INTO products(pro_name, pro_price, pro_cost, pro_cat, cat_id, pro_barcode, pro_description, garment_type)
            VALUES(@ProName, @ProPrice, @ProCost,
                   NULLIF(@ProCat, ''),
                   @CatId,
                   NULLIF(@ProBarcode, ''),
                   NULLIF(@ProDescription, ''),
                   NULLIF(@GarmentType, ''))",
            new
            {
                p.ProName, p.ProPrice, p.ProCost,
                ProCat        = p.ProCat         ?? string.Empty,
                p.CatId,
                ProBarcode    = p.ProBarcode     ?? string.Empty,
                ProDescription= p.ProDescription ?? string.Empty,
                GarmentType   = p.GarmentType    ?? string.Empty
            });
    }

    public async Task UpdateAsync(Product p)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"
            UPDATE products
            SET pro_name        = @ProName,
                pro_price       = @ProPrice,
                pro_cost        = @ProCost,
                pro_cat         = NULLIF(@ProCat, ''),
                cat_id          = @CatId,
                pro_barcode     = NULLIF(@ProBarcode, ''),
                pro_description = NULLIF(@ProDescription, ''),
                garment_type    = NULLIF(@GarmentType, '')
            WHERE pro_id=@ProId",
            new
            {
                p.ProId, p.ProName, p.ProPrice, p.ProCost,
                ProCat         = p.ProCat         ?? string.Empty,
                p.CatId,
                ProBarcode     = p.ProBarcode     ?? string.Empty,
                ProDescription = p.ProDescription ?? string.Empty,
                GarmentType    = p.GarmentType    ?? string.Empty
            });
    }

    public async Task DeleteAsync(int proId)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync("UPDATE products SET is_active=0 WHERE pro_id=@id", new { id = proId });
    }
}

public class StockService
{
    private readonly DbConnectionFactory _db;
    public StockService(DbConnectionFactory db) => _db = db;

    public async Task<List<Stock>> GetAllAsync()
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<Stock>(@"
            SELECT s.stock_id AS StockId, s.pro_id AS ProId,
                   p.pro_name AS ProductName, p.pro_barcode AS ProBarcode,
                   p.pro_cat AS Category, o.outlet_name AS OutletName,
                   IFNULL(s.outlet_id, 0) AS OutletId,
                   s.quantity_in AS QuantityIn, s.quantity_sold AS QuantitySold,
                   (s.quantity_in - s.quantity_sold) AS QuantityCurrent,
                   s.reorder_level AS ReorderLevel, s.last_updated AS LastUpdated
            FROM stocks s
            JOIN products p ON s.pro_id=p.pro_id
            LEFT JOIN outlets o ON s.outlet_id=o.outlet_id
            ORDER BY p.pro_name");
        return r.ToList();
    }

    public async Task<List<Stock>> GetLowStockAsync()
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<Stock>(@"
            SELECT s.stock_id AS StockId, s.pro_id AS ProId,
                   p.pro_name AS ProductName, p.pro_barcode AS ProBarcode,
                   p.pro_cat AS Category, o.outlet_name AS OutletName,
                   IFNULL(s.outlet_id, 0) AS OutletId,
                   s.quantity_in AS QuantityIn, s.quantity_sold AS QuantitySold,
                   (s.quantity_in - s.quantity_sold) AS QuantityCurrent,
                   s.reorder_level AS ReorderLevel, s.last_updated AS LastUpdated
            FROM stocks s
            JOIN products p ON s.pro_id=p.pro_id
            LEFT JOIN outlets o ON s.outlet_id=o.outlet_id
            WHERE (s.quantity_in - s.quantity_sold) <= s.reorder_level
            ORDER BY (s.quantity_in - s.quantity_sold) ASC");
        return r.ToList();
    }

    // Sold = this outlet's bills that are not cancelled, minus refunds. Fixes the double counting
    // from before the sale code stopped adding on top of trg_stock_update_on_sale.
    public async Task<int> RecountSoldFromBillsAsync()
    {
        using var conn = _db.CreateConnection();
        return await conn.ExecuteAsync(@"
            UPDATE stocks s
            LEFT JOIN (
              SELECT ii.pro_id, i.outlet_id,
                     SUM(ii.quantity - IFNULL((SELECT SUM(ri.quantity) FROM refund_items ri WHERE ri.item_id = ii.item_id), 0)) AS qty
              FROM invoice_items ii
              JOIN invoices i ON i.invoice_id = ii.invoice_id
              WHERE i.is_void = 0 AND ii.pro_id IS NOT NULL AND i.outlet_id IS NOT NULL
              GROUP BY ii.pro_id, i.outlet_id
            ) r ON r.pro_id = s.pro_id AND r.outlet_id = s.outlet_id
            SET s.quantity_sold = GREATEST(0, IFNULL(r.qty, 0)), s.last_updated = NOW()
            WHERE s.outlet_id IS NOT NULL AND s.quantity_sold <> GREATEST(0, IFNULL(r.qty, 0))");
    }

    public async Task AddStockAsync(int proId, int outletId, int qty, int reorderLevel)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"
            INSERT INTO stocks(pro_id, outlet_id, quantity_in, quantity_sold, reorder_level)
            VALUES(@p, @o, @q, 0, @r)
            ON DUPLICATE KEY UPDATE
            quantity_in = quantity_in + @q, reorder_level = @r, last_updated = NOW()",
            new { p = proId, o = outletId, q = qty, r = reorderLevel });
    }
}
