using AuditLog.Api.Data;
using AuditLog.Api.Hashing;
using AuditLog.Api.Helper;
using AuditLog.Api.Interface;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Repositories;
using AuditLog.Api.Service;
using AuditLog.Api.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

builder.Services.AddDbContext<AuditDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));

builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddScoped<IAuditRepository, AuditRepository>();
builder.Services.AddScoped<IAuditWriteService, AuditWriteService>();
builder.Services.AddScoped<IAuditReadRepository, AuditReadRepository>();
builder.Services.AddScoped<IAuditReadService, AuditReadService>();
builder.Services.AddScoped<IAuditRetentionService, AuditRetentionService>();
builder.Services.AddScoped<IAuditRedactionService, AuditRedactionService>();
builder.Services.AddScoped<IAuditExportService, AuditExportService>();
builder.Services.AddScoped<IAuditComplianceService, AuditComplianceService>();

var app = builder.Build();

// Without the secret key nothing can be written or verified, so the service refuses to start.
if (string.IsNullOrEmpty(app.Configuration[CommonConstants.ChainKeySetting]))
    throw new InvalidOperationException($"{CommonConstants.ChainKeySetting} is not configured.");

// Apply pending migrations at startup, so a fresh database gets its tables.
using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<AuditDbContext>().Database.Migrate();
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.UseAuthorization();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapControllers();

app.Run();