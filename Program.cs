using HusnaPOS.Data;
using HusnaPOS.Services;
using System.IO;

var builder = WebApplication.CreateBuilder(args);

// --- DATABASE & SSL CONFIGURATION ---
// 1. Get the current connection string
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

// 2. Handle DigitalOcean's SSL Certificate
var caCert = Environment.GetEnvironmentVariable("CA_CERT");
if (!string.IsNullOrEmpty(caCert))
{
    string tempCertPath = Path.Combine(Path.GetTempPath(), "ca-certificate.crt");
    File.WriteAllText(tempCertPath, caCert);
    
    if (!string.IsNullOrEmpty(connectionString))
    {
        if (!connectionString.EndsWith(";")) connectionString += ";";
        connectionString += $"SslCa={tempCertPath};SslMode=Required;";
        
        // 3. OVERRIDE the configuration in memory
        // This makes sure the Factory gets the SSL version when it asks for it
        builder.Configuration["ConnectionStrings:DefaultConnection"] = connectionString;
    }
}

// 4. Register the Factory normally
// This will now work because the Factory will ask for IConfiguration (which is built-in)
builder.Services.AddSingleton<DbConnectionFactory>();
// --- END DATABASE CONFIGURATION ---

builder.Services.AddRazorPages();
builder.Services.AddServerSideBlazor();

// Register Application Services
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<LookupService>();
builder.Services.AddScoped<ProductService>();
builder.Services.AddScoped<StockService>();
builder.Services.AddScoped<CustomerService>();
builder.Services.AddScoped<InvoiceService>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<ExpenseService>();
builder.Services.AddScoped<SupplierService>();
builder.Services.AddScoped<PromotionService>();
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<MeasurementService>();
builder.Services.AddScoped<DashboardService>();
builder.Services.AddScoped<ReportService>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();

app.MapBlazorHub();
app.MapFallbackToPage("/_Host");

app.Run();
