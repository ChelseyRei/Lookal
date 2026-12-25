using Lookal.Web.Data;
using Lookal.Web.Middleware;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews();

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(
        builder.Configuration.GetConnectionString("Default"),
        npgsql => npgsql.EnableRetryOnFailure(
            maxRetryCount: 3,
            maxRetryDelay: TimeSpan.FromSeconds(5),
            errorCodesToAdd: null)));

// Keep Identity password options aligned with RegisterViewModel so DbInitializer seeding accepts the same 8+ char letter+digit passwords.
builder.Services
    .AddIdentity<ApplicationUser, IdentityRole<Guid>>(options =>
    {
        options.User.RequireUniqueEmail = false;
        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    })
    .AddEntityFrameworkStores<AppDbContext>();

builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<IAccountService>(sp => sp.GetRequiredService<AccountService>());

// dev-only ung developmentotpservice pra di tahimik na ma-reject lahat ng otp sa production
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddScoped<IOtpService, DevelopmentOtpService>();
}
else
{
    throw new InvalidOperationException(
        "No production IOtpService is configured. Register a real SMS/OTP provider before running outside Development.");
}

builder.Services.AddLookalTaskEngine();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseMiddleware<SuspendedAccountMiddleware>();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

if (!EF.IsDesignTime)
{
    try
    {
        await DbInitializer.SeedAsync(app.Services, app.Environment);
    }
    catch (Exception ex)
    {
        // iwas crash agad sa startup pag di pa naka-migrate o offline ung local postgres
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
        logger.LogError(
            ex,
            "Database seeding failed on startup. Confirm PostgreSQL is running and apply migrations with: dotnet ef database update --project src/Lookal.Web");
    }
}

app.Run();