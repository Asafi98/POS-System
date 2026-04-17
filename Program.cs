using HusnaPOS.Data;
using HusnaPOS.Services;
using System.IO;

var builder = WebApplication.CreateBuilder(args);

// --- DATABASE & SSL CONFIGURATION ---
// 1. Pull the connection string from appsettings.json or Environment Variables
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

// 2. Handle DigitalOcean's SSL Certificate
var caCert = Environment.GetEnvironmentVariable("CA_CERT");
if (!string.IsNullOrEmpty(caCert))
{
    // Create a temporary file for the certificate (Required by MySQL drivers)
    string tempCertPath = Path.Combine(Path.GetTempPath(), "ca-certificate.crt");
    File.WriteAllText(tempCertPath, caCert);
    
    // Append SSL requirements to the connection string
    // This ensures it uses the certificate we just saved
    if (!connectionString.EndsWith(";")) connectionString += ";";
    connectionString += $"SslCa={tempCertPath};SslMode=Required;";
}

// 3. Register the Factory using the verified connection string
builder.Services.AddSingleton(new DbConnectionFactory(connectionString));
// --- END DATABASE CONFIGURATION ---

// Add services to the container.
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

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms.
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();

app.MapBlazorHub();
app.MapFallbackToPage("/_Host");

app.Run();
