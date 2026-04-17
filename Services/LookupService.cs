using Dapper;
using HusnaPOS.Data;
using HusnaPOS.Models;

namespace HusnaPOS.Services;

public class LookupService
{
    private readonly DbConnectionFactory _db;
    public LookupService(DbConnectionFactory db) => _db = db;

    public async Task<List<Category>> GetCategoriesAsync()
    {
        using var conn = _db.CreateConnection();
        // Added backticks around categories just in case
        var r = await conn.QueryAsync<Category>(
            "SELECT cat_id AS CatId, cat_name AS CatName, cat_description AS CatDescription, is_active AS IsActive FROM `categories` WHERE is_active=1 ORDER BY cat_name");
        return r.ToList();
    }

    public async Task<List<Outlet>> GetOutletsAsync()
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<Outlet>(
            "SELECT outlet_id AS OutletId, outlet_name AS OutletName, outlet_address AS OutletAddress, outlet_phone AS OutletPhone, is_active AS IsActive FROM `outlets` WHERE is_active=1");
        return r.ToList();
    }

    public async Task<List<ExpenseType>> GetExpenseTypesAsync()
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<ExpenseType>(
            "SELECT expense_type_id AS ExpenseTypeId, type_name AS TypeName, type_description AS TypeDescription, is_active AS IsActive FROM `expense_types` WHERE is_active=1 ORDER BY type_name");
        return r.ToList();
    }

    public async Task<List<PaymentTypeModel>> GetPaymentTypesAsync()
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<PaymentTypeModel>(
            "SELECT payment_type_id AS PaymentTypeId, type_name AS TypeName FROM `payment_types` WHERE is_active=1");
        return r.ToList();
    }

    public async Task<List<UserRole>> GetRolesAsync()
    {
        using var conn = _db.CreateConnection();
        var r = await conn.QueryAsync<UserRole>("SELECT role_id AS RoleId, role_name AS RoleName FROM `user_roles`");
        return r.ToList();
    }
}
