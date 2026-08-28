using HusnaPOS.Data;
using HusnaPOS.Services;
using System.IO;

var builder = WebApplication.CreateBuilder(args);

// --- DATABASE & SSL CONFIGURATION ---
// Handle DigitalOcean's SSL Certificate for BOTH branch connection strings.
var caCert = Environment.GetEnvironmentVariable("CA_CERT");
if (!string.IsNullOrEmpty(caCert))
{
    string tempCertPath = Path.Combine(Path.GetTempPath(), "ca-certificate.crt");
    File.WriteAllText(tempCertPath, caCert);

    foreach (var key in new[] { "MalirConnection", "NewBranchConnection" })
    {
        var cs = builder.Configuration.GetConnectionString(key);
        if (!string.IsNullOrEmpty(cs))
        {
            if (!cs.EndsWith(";")) cs += ";";
            cs += $"SslCa={tempCertPath};SslMode=Required;";
            builder.Configuration[$"ConnectionStrings:{key}"] = cs;
        }
    }
}

// BranchContext must be registered BEFORE DbConnectionFactory (it depends on it)
builder.Services.AddScoped<HusnaPOS.Services.BranchContext>();
// IMPORTANT: DbConnectionFactory is Scoped (not Singleton) because it reads
// BranchContext which is per-user-session (per Blazor circuit).
builder.Services.AddScoped<DbConnectionFactory>();
// --- END DATABASE CONFIGURATION ---

builder.Services.AddRazorPages();
builder.Services.AddServerSideBlazor()
    .AddHubOptions(options =>
    {
        // Raised so scanned measurement-form uploads (images/PDFs) can transfer over the circuit
        options.MaximumReceiveMessageSize = 15 * 1024 * 1024; // 15 MB
    });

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
