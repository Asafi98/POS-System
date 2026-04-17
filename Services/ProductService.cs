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
                   pro_barcode AS ProBarcode, IFNULL(profit_margin, 0) AS ProfitMargin,
                   is_active AS IsActive
            FROM products
            WHERE is_active=1 AND (pro_name LIKE @t OR pro_barcode LIKE @b OR pro_cat LIKE @t)",
            new { t = $"%{text}%", b = text });
        return r.ToList();
    }

    public async Task AddAsync(Product p)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(@"
            INSERT INTO products(pro_name, pro_price, pro_cost, pro_cat, cat_id, pro_barcode, pro_description)
            VALUES(@ProName, @ProPrice, @ProCost,
                   NULLIF(@ProCat, ''),
                   @CatId,
                   NULLIF(@ProBarcode, ''),
                   NULLIF(@ProDescription, ''))",
            new
            {
                p.ProName, p.ProPrice, p.ProCost,
                ProCat        = p.ProCat         ?? string.Empty,
                p.CatId,
                ProBarcode    = p.ProBarcode     ?? string.Empty,
                ProDescription= p.ProDescription ?? string.Empty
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
                pro_description = NULLIF(@ProDescription, '')
            WHERE pro_id=@ProId",
            new
            {
                p.ProId, p.ProName, p.ProPrice, p.ProCost,
                ProCat         = p.ProCat         ?? string.Empty,
                p.CatId,
                ProBarcode     = p.ProBarcode     ?? string.Empty,
                ProDescription = p.ProDescription ?? string.Empty
            });
    }

    public async Task DeleteAsync(int proId)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync("UPDATE products SET is_active=0 WHERE pro_id=@id", new { id = proId });
    }
}
