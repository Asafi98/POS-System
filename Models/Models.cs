namespace HusnaPOS.Models;

// ─────────────────────────────────────────
//  LOOKUP / REFERENCE MODELS
// ─────────────────────────────────────────

public class Category
{
    public int CatId { get; set; }
    public string CatName { get; set; } = "";
    public string? CatDescription { get; set; }
    public bool IsActive { get; set; } = true;
}

public class ExpenseType
{
    public int ExpenseTypeId { get; set; }
    public string TypeName { get; set; } = "";
    public string? TypeDescription { get; set; }
    public bool IsActive { get; set; } = true;
}

public class PaymentTypeModel
{
    public int PaymentTypeId { get; set; }
    public string TypeName { get; set; } = "";
}

public class Outlet
{
    public int OutletId { get; set; }
    public string OutletName { get; set; } = "";
    public string? OutletAddress { get; set; }
    public string? OutletPhone { get; set; }
    public bool IsActive { get; set; } = true;
}

public class UserRole
{
    public int RoleId { get; set; }
    public string RoleName { get; set; } = "";
}

// ─────────────────────────────────────────
//  CORE ENTITY MODELS
// ─────────────────────────────────────────

public class Customer
{
    public int CustomerId { get; set; }
    public string CustomerName { get; set; } = "";
    public string CustomerPhone { get; set; } = "";
    public string? CustomerAddress { get; set; }
    public string? CustomerEmail { get; set; }
    public string? CustomerNotes { get; set; }
    public DateTime DateAcquired { get; set; } = DateTime.Today;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}

public class Vendor
{
    public int VendorId { get; set; }
    public string VendorName { get; set; } = "";
    public string? VendorPhone { get; set; }
    public string? VendorAddress { get; set; }
    public string? VendorLocation { get; set; }
    public string? VendorEmail { get; set; }
    public string? VendorCategory { get; set; }
    public decimal TotalAmountDue { get; set; }
    public decimal TotalAmountPaid { get; set; }
    public decimal Balance { get; set; }
    public DateTime? LastPaymentDate { get; set; }
    public bool IsActive { get; set; } = true;
}

public class VendorPayment
{
    public int PaymentId { get; set; }
    public int VendorId { get; set; }
    public string VendorName { get; set; } = "";
    public decimal AmountPaid { get; set; }
    public DateTime PaymentDate { get; set; } = DateTime.Today;
    public string? PaymentMethod { get; set; }
    public string? PaymentNotes { get; set; }
    public string? RecordedBy { get; set; }
}

public class Product
{
    public int ProId { get; set; }
    public string ProName { get; set; } = "";
    public decimal ProPrice { get; set; }
    public decimal ProCost { get; set; }
    public string ProCat { get; set; } = "";
    public int? CatId { get; set; }
    public string? ProBarcode { get; set; }
    public string? ProDescription { get; set; }
    public string? GarmentType { get; set; }
    public decimal ProfitMargin { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Stock
{
    public int StockId { get; set; }
    public int ProId { get; set; }
    public string ProductName { get; set; } = "";
    public string? ProBarcode { get; set; }
    public string? Category { get; set; }
    public string? OutletName { get; set; }
    public int OutletId { get; set; }
    public int QuantityIn { get; set; }
    public int QuantitySold { get; set; }
    public int QuantityCurrent { get; set; }
    public int ReorderLevel { get; set; }
    public DateTime LastUpdated { get; set; }
}

// ─────────────────────────────────────────
//  TRANSACTION MODELS
// ─────────────────────────────────────────

public class CartItem
{
    public int? ProId { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public decimal Cost { get; set; }
    public int Quantity { get; set; } = 1;
    public string? Notes { get; set; }
    public string? Category { get; set; }
    public string? GarmentType { get; set; }
    public string? OutsourceBookNo { get; set; }
    public decimal Total => Price * Quantity;
    public decimal Profit => (Price - Cost) * Quantity;
}

// Tailoring work, recognised by category or by name, in both the new format
// ("OTM - Shirt") and the older ones ("order to make shirt", "Ladies Suit Stitching").
// "Stitch" mid-name is ready-made stock ("Suit Grey DB Stitch (M)"), so it only counts at the end.
public static class TailoringItems
{
    static readonly System.Text.RegularExpressions.Regex NamePattern = new(
        @"(^|[^a-z])(otm|order to make|make to order|stit{0,1}ching)([^a-z]|$)|(^|[^a-z])stitch *$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    public static bool Matches(string? name, string? category) =>
        string.Equals(category, "Unstitched", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(category, "Services", StringComparison.OrdinalIgnoreCase) ||
        (NamePattern.IsMatch(name ?? "") && !(name ?? "").Contains("shoe", StringComparison.OrdinalIgnoreCase));
}

// Which sold items go to the factory's Outsourcing page: a listed garment type or exact name, or a
// stitching/OTM item for an outsourced garment in any spelling. In-house words win, so "Coat Collar
// Shirt" stays in-house. Keep the patterns in step with OutsourceMatchSql in the Factory app.
public class OutsourceRules
{
    public HashSet<string> GarmentTypes { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> ArticleNames { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public bool Matches(string? name, string? garmentType) =>
        (!string.IsNullOrWhiteSpace(garmentType) && GarmentTypes.Contains(garmentType.Trim())) ||
        (!string.IsNullOrWhiteSpace(name) && ArticleNames.Contains(name.Trim())) ||
        IsOutsourcedGarment((name ?? "").ToLowerInvariant());

    static bool IsOutsourcedGarment(string n) =>
        System.Text.RegularExpressions.Regex.IsMatch(n, @"(^|[^a-z])(otm|order to make|make to order|stit{0,1}ching)([^a-z]|$)|(^|[^a-z])stitch *$") &&
        !System.Text.RegularExpressions.Regex.IsMatch(n, @"(^|[^a-z])(kameez|qameez|shalwar|shirts?|kurta|kurti|jubba|ladies|lady|pajama|night suit|kids?|co-?[oa]rd|courd)([^a-z]|$)") &&
        System.Text.RegularExpressions.Regex.IsMatch(n, @"(^|[^a-z])(p[ae]nts?|trousers?|coats?|blazers?|jackets?|sherwanis?|wais?t? ?coats?|(2|3|two|three)[)]?[ -]*(pcs?|pieces?))([^a-z]|$)");
}

public class Invoice
{
    public int InvoiceId { get; set; }
    public int? CustomerId { get; set; }
    public string CustomerName { get; set; } = "";
    public string? CustomerPhone { get; set; }
    public int? OutletId { get; set; }
    public string? OutletName { get; set; }
    public bool IsDoorstep { get; set; }
    public string PaymentType { get; set; } = "";
    public decimal Subtotal { get; set; }
    public decimal DiscountPct { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal AmountPayed { get; set; }
    public decimal Balance { get; set; }
    public DateTime? TrialDate { get; set; }
    public DateTime InvoiceDate { get; set; }
    public string? InvoiceNotes { get; set; }
    public string? CreatedBy { get; set; }
    public bool IsVoid { get; set; }
    public int ItemCount { get; set; }

    // Derived, not stored: a Recovery invoice (created via InsertRecoveryAsync)
    // never has invoice_items rows, while a real Sale always has at least one.
    // Any query that needs this to be accurate MUST select ItemCount.
    public string InvoiceType => ItemCount == 0 ? "Recovery" : "Sale";
}

public class InvoiceItem
{
    public int ItemId { get; set; }
    public int InvoiceId { get; set; }
    public int? ProId { get; set; }
    public string ProductName { get; set; } = "";
    public decimal ProductCost { get; set; }
    public decimal UnitPrice { get; set; }
    public int Quantity { get; set; }
    public decimal LineTotal { get; set; }
    public decimal LineProfit { get; set; }
    public string? ItemNotes { get; set; }
}

public class Order
{
    public int OrderId { get; set; }
    public string? BookNo { get; set; }
    public int? InvoiceId { get; set; }
    public int? CustomerId { get; set; }
    public string CustomerName { get; set; } = "";
    public int? OutletId { get; set; }
    public string? OutletName { get; set; }
    public string OrderStatus { get; set; } = "Pending";
    public DateTime? TrialDate { get; set; }
    public DateTime? DeliveryDate { get; set; }
    public string? OrderNotes { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public List<OrderItem> Items { get; set; } = new();

    public string ItemsSummary =>
        Items.Any()
            ? string.Join(", ", Items.Select(i => $"{i.ProductName} ×{i.Quantity}"))
            : "—";

    public bool HasUnstitched =>
        Items.Any(i => i.IsOutsourced || TailoringItems.Matches(i.ProductName, i.ProCat));

    // Computed order-level status from per-item statuses
    public string ComputedStatus
    {
        get
        {
            if (!Items.Any()) return OrderStatus;
            var statuses = Items.Select(i => i.ItemStatus).Distinct().ToList();
            if (statuses.Count == 1) return statuses[0];
            if (statuses.All(s => s == "Delivered")) return "Delivered";
            if (statuses.All(s => s == "Cancelled")) return "Cancelled";
            return "Partial";
        }
    }
}

public class OrderStatusHistory
{
    public int HistoryId { get; set; }
    public int OrderId { get; set; }
    public int? OrderItemId { get; set; }
    public string Status { get; set; } = "";
    public DateTime ChangedAt { get; set; }
    public string? ChangedBy { get; set; }
}

public class OrderItem
{
    public int OrderItemId { get; set; }
    public int OrderId { get; set; }
    public int? ProId { get; set; }
    public string ProductName { get; set; } = "";
    public string? ProCat { get; set; }
    public int Quantity { get; set; } = 1;
    public int CancelledQty { get; set; }
    public int ActiveQty => Quantity - CancelledQty;
    public string? ItemNotes { get; set; }
    public string ItemStatus { get; set; } = "Pending";
    public string? GarmentType { get; set; }
    public bool IsOutsourced { get; set; }
    public string? OutsourceVendor { get; set; }
    public string? OutsourceBookNo { get; set; }
    public DateTime? SentToFactoryAt { get; set; }
    public DateTime? FactoryAcceptedAt { get; set; }
    public DateTime? SentToShopAt { get; set; }
}

public class Expense
{
    public int ExpenseId { get; set; }
    public int? ExpenseTypeId { get; set; }
    public string ExpenseType { get; set; } = "";
    public string ExpenseName { get; set; } = "";
    public decimal ExpenseAmount { get; set; }
    public int? OutletId { get; set; }
    public string? OutletName { get; set; }
    public int? VendorId { get; set; }
    public DateTime ExpenseDate { get; set; } = DateTime.Today;
    public string? ExpenseNotes { get; set; }
    public string? RecordedBy { get; set; }
}

public class Promotion
{
    public int PromoId { get; set; }
    public string PromoName { get; set; } = "";
    public decimal DiscountPct { get; set; }
    public string? Category { get; set; }
    public int? CatId { get; set; }
    public DateTime? ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Refund
{
    public int RefundId { get; set; }
    public int InvoiceId { get; set; }
    public decimal RefundAmount { get; set; }
    public string? RefundReason { get; set; }
    public DateTime RefundDate { get; set; }
    public string? ProcessedBy { get; set; }
}

public class RefundItem
{
    public int RefundItemId { get; set; }
    public int RefundId { get; set; }
    public int? ItemId { get; set; }
    public string ProductName { get; set; } = "";
    public int Quantity { get; set; }
    public decimal RefundAmount { get; set; }
}

public class AppUser
{
    public int UserId { get; set; }
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string? FullName { get; set; }
    public int? RoleId { get; set; }
    public string? RoleName { get; set; }
    public int? OutletId { get; set; }
    public bool IsActive { get; set; } = true;
}

public class CustomerPayment
{
    public int CpId { get; set; }
    public int CustomerId { get; set; }
    public string CustomerName { get; set; } = "";
    public int? InvoiceId { get; set; }
    public decimal AmountReceived { get; set; }
    public DateTime PaymentDate { get; set; } = DateTime.Today;
    public string? PaymentMethod { get; set; }
    public string? PaymentNotes { get; set; }
}

// ─────────────────────────────────────────
//  MEASUREMENT MODELS
// ─────────────────────────────────────────

public class ShirtMeasurement
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public string? Length { get; set; }
    public string? Chest { get; set; }
    public string? Waist { get; set; }
    public string? Hips { get; set; }
    public string? Shoulder { get; set; }
    public string? Sleeve { get; set; }
    public string? Collar { get; set; }
    public string? Cuff { get; set; }
    public string? Bicep { get; set; }
    public string? Forearm { get; set; }
    public string? Comments { get; set; }
}

public class MeasurementDashboardStats
{
    public int TotalCustomers { get; set; }
    public int TotalSizes { get; set; }
    public int TotalFiles { get; set; }
    public int ArticleTypes { get; set; }
}

public class PantMeasurement
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public string? Waist { get; set; }
    public string? Hips { get; set; }
    public string? FLength { get; set; }
    public string? InnerLength { get; set; }
    public string? KBalance { get; set; }
    public string? Bottom { get; set; }
    public string? Thigh { get; set; }
    public string? Fly { get; set; }
    public string? BFly { get; set; }
    public string? Seat { get; set; }
    public string? Comments { get; set; }
}

public class WaistcoatMeasurement
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public string? Length { get; set; }
    public string? Chest { get; set; }
    public string? Waist { get; set; }
    public string? Hips { get; set; }
    public string? Shoulder { get; set; }
    public string? CrossBack { get; set; }
    public string? Armhole { get; set; }
    public string? Comments { get; set; }
}

public class ShalwarKameezMeasurement
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public string? KLength { get; set; }
    public string? KChest { get; set; }
    public string? KWaist { get; set; }
    public string? KHips { get; set; }
    public string? KShoulder { get; set; }
    public string? KSleeve { get; set; }
    public string? KCollar { get; set; }
    public string? KDaman { get; set; }
    public string? SLength { get; set; }
    public string? SWaist { get; set; }
    public string? SHips { get; set; }
    public string? SBottom { get; set; }
    public string? SThigh { get; set; }
    public string? Comments { get; set; }
}

public class CoatMeasurement
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public string CoatType { get; set; } = "Coat";
    public string? Length { get; set; }
    public string? Chest { get; set; }
    public string? Waist { get; set; }
    public string? Hips { get; set; }
    public string? Shoulder { get; set; }
    public string? Sleeve { get; set; }
    public string? BackLength { get; set; }
    public string? CrossBack { get; set; }
    public string? Armhole { get; set; }
    public string? Collar { get; set; }
    public string? Lapel { get; set; }
    public string? Comments { get; set; }
}

public class MeasurementScan
{
    public int ScanId { get; set; }
    public int CustomerId { get; set; }
    public string GarmentType { get; set; } = "";
    public string? FileName { get; set; }
    public string ContentType { get; set; } = "";
    public byte[] FileData { get; set; } = Array.Empty<byte>();
    public DateTime UploadedAt { get; set; }

    public string DataUri => $"data:{ContentType};base64,{Convert.ToBase64String(FileData)}";
    public bool IsImage => ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
    public bool IsPdf => ContentType.Equals("application/pdf", StringComparison.OrdinalIgnoreCase);
}

public class Suit2PieceMeasurement
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public string? JLength { get; set; }
    public string? JChest { get; set; }
    public string? JWaist { get; set; }
    public string? JHips { get; set; }
    public string? JShoulder { get; set; }
    public string? JSleeve { get; set; }
    public string? JBackLength { get; set; }
    public string? JCrossBack { get; set; }
    public string? TWaist { get; set; }
    public string? THips { get; set; }
    public string? TLength { get; set; }
    public string? TInnerLength { get; set; }
    public string? TThigh { get; set; }
    public string? TBottom { get; set; }
    public string? Comments { get; set; }
}

// ─────────────────────────────────────────
//  ANALYTICS MODELS
// ─────────────────────────────────────────

public class DailySales
{
    public DateTime SaleDate { get; set; }
    public int SaleDay { get; set; }
    public string? OutletName { get; set; }
    public int TotalInvoices { get; set; }
    public int TotalUnits { get; set; }
    public decimal GrossRevenue { get; set; }
    public decimal GrossProfit { get; set; }
    public decimal TotalDiscounts { get; set; }
}

public class DailyExpenseDetail
{
    public int Day { get; set; }
    public decimal TotalAmount { get; set; }
    public string Breakdown { get; set; } = "";
}

public class TopProduct
{
    public string ProductName { get; set; } = "";
    public string? Category { get; set; }
    public int TotalSold { get; set; }
    public decimal TotalRevenue { get; set; }
    public decimal TotalProfit { get; set; }
}

public class DashboardStats
{
    public decimal TotalSales { get; set; }
    public decimal TotalProfit { get; set; }
    public int TotalCustomers { get; set; }
    public int PendingOrdersCount { get; set; }
    public int LowStockCount { get; set; }
    public decimal TotalOutstandingFromCustomers { get; set; }
    public decimal TotalOutstandingToVendors { get; set; }
    public int TodayInvoices { get; set; }
    public decimal TodaySales { get; set; }
}

public class VendorPurchase
{
    public int PurchaseId { get; set; }
    public int VendorId { get; set; }
    public string VendorName { get; set; } = "";
    public string ItemsDescription { get; set; } = "";
    public decimal TotalAmount { get; set; }
    public decimal AmountPaid { get; set; }
    public decimal Balance => TotalAmount - AmountPaid;
    public string? PaymentMethod { get; set; }
    public DateTime PurchaseDate { get; set; } = DateTime.Today;
    public string? Notes { get; set; }
    public string? RecordedBy { get; set; }
}

public class OrderItemRemark
{
    public int RemarkId { get; set; }
    public int OrderId { get; set; }
    public int OrderItemId { get; set; }
    public string RemarkText { get; set; } = "";
    public string? RemarkType { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
}

public class OutsourceSetting
{
    public int Id { get; set; }
    public string GarmentType { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}

public class GarmentTypeSummary
{
    public string GarmentType { get; set; } = "";
    public int TotalOrdered { get; set; }
    public int Delivered { get; set; }
    public int InProgress { get; set; }
    public int Returned { get; set; }
    public int Altered { get; set; }
    public int TrialDone { get; set; }
}

public class DailyReportData
{
    public DateTime StartDate { get; set; }
    public DateTime EndDate   { get; set; }
    public List<Invoice>         Invoices     { get; set; } = new();
    public List<Order>           Orders       { get; set; } = new();
    public List<Expense>         Expenses     { get; set; } = new();
    public List<CustomerPayment> Payments     { get; set; } = new();
    // invoice_id → list of items (populated by ReportService)
    public Dictionary<int, List<InvoiceItem>> InvoiceItems { get; set; } = new();
    // order_id → list of items (populated by ReportService)
    public Dictionary<int, List<OrderItem>>   OrderItems   { get; set; } = new();
    
    public decimal TotalSales             { get; set; }
    public decimal TotalCashReceived      { get; set; }
    public decimal TotalOutstanding       { get; set; }
    public decimal TotalExpenses          { get; set; }
    public decimal TotalPaymentsReceived  { get; set; }
    public decimal NetProfit              { get; set; }
    
    // NEW: KPI Metrics for Finance
    public decimal CashCollectionRate     { get; set; }
    public decimal OutstandingPercentage  { get; set; }
    public decimal AverageInvoiceValue    { get; set; }
    public decimal ExpensePercentage      { get; set; }
    
    // NEW: Invoice Status Breakdown
    public int FullyPaidInvoiceCount      { get; set; }
    public int CreditInvoiceCount         { get; set; }
    public int PartiallyPaidInvoiceCount  { get; set; }
    public decimal CreditAmount           { get; set; }
    public decimal PartiallyPaidAmount    { get; set; }
    public decimal PartiallyPaidOutstanding { get; set; }
    
    // NEW: Payment Method Breakdown
    public Dictionary<string, decimal> PaymentsByMethod { get; set; } = new();
    
    // NEW: Top Customers
    public List<(string CustomerName, decimal Sales, decimal Outstanding)> TopCustomers { get; set; } = new();
    public List<(string CustomerName, decimal Outstanding)> TopOutstandingCustomers { get; set; } = new();
    
    // NEW: Expense Breakdown
    public Dictionary<string, decimal> ExpensesByType { get; set; } = new();
}
