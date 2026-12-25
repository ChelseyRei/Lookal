using System.ComponentModel.DataAnnotations;
using Lookal.Tests.Helpers;
using Lookal.Web.Data;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Lookal.Web.ViewModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace Lookal.Tests.Services;

[TestFixture]
public class AccountServiceTests
{
    private static readonly TimeZoneInfo ManilaZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");

    private sealed class FakeOtpService : IOtpService
    {
        public int SendCount { get; private set; }
        public Task SendCodeAsync(string phoneNumber)
        {
            SendCount++;
            return Task.CompletedTask;
        }

        public Task<bool> VerifyCodeAsync(string phoneNumber, string code) =>
            Task.FromResult(code == "123456");
    }

    private static (ServiceProvider Provider, FakeOtpService Otp) CreateProvider()
    {
        var dbName = $"lookal_account_test_{Guid.NewGuid():N}";
        var otp = new FakeOtpService();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(dbName));
        services.AddIdentityCore<ApplicationUser>()
            .AddEntityFrameworkStores<AppDbContext>();
        services.AddSingleton<IOtpService>(otp);
        services.AddScoped<AccountService>();

        return (services.BuildServiceProvider(), otp);
    }

    [TestCase("09171234567", "+639171234567")]
    [TestCase("0917 123 4567", "+639171234567")]
    [TestCase("0917-123-4567", "+639171234567")]
    [TestCase("+639171234567", "+639171234567")]
    [TestCase("+63 917-123-4567", "+639171234567")]
    [TestCase("639171234567", "+639171234567")]
    public void NormalizePhone_ValidPhilippineFormats_ReturnsCanonicalFormat(string raw, string expected)
    {
        // act
        var normalized = AccountService.NormalizePhone(raw);

        // assert
        Assert.That(normalized, Is.EqualTo(expected));
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("08171234567")]
    [TestCase("+638171234567")]
    [TestCase("0917123456")]
    [TestCase("091712345678")]
    [TestCase("0917-123-456a")]
    public void NormalizePhone_InvalidFormats_ReturnsNull(string raw)
    {
        // act
        var normalized = AccountService.NormalizePhone(raw);

        // assert
        Assert.That(normalized, Is.Null);
    }

    [Test]
    public void RegisterViewModel_AgeBoundaryInManilaTimezone_EnforcesE105()
    {
        // arrange
        var todayManila = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, ManilaZone));

        var underage = new RegisterViewModel
        {
            FullName = "Young User",
            DateOfBirth = todayManila.AddYears(-18).AddDays(1),
            PhoneNumber = "09171234567",
            Password = "Password1"
        };

        var exactly18 = new RegisterViewModel
        {
            FullName = "Adult User",
            DateOfBirth = todayManila.AddYears(-18),
            PhoneNumber = "09171234567",
            Password = "Password1"
        };

        // act
        var underageResults = underage.Validate(new ValidationContext(underage)).ToList();
        var adultResults = exactly18.Validate(new ValidationContext(exactly18)).ToList();

        // assert
        Assert.That(underageResults, Has.Count.EqualTo(1));
        Assert.That(underageResults[0].ErrorMessage, Is.EqualTo(ErrorMessages.E105));
        Assert.That(underageResults[0].MemberNames, Contains.Item(nameof(RegisterViewModel.DateOfBirth)));
        Assert.That(adultResults, Is.Empty);
    }

    [Test]
    public async Task StartRegistrationAsync_HandlesInvalidPhoneDuplicatePhoneAndValidPendingHash()
    {
        // arrange
        await using var provider = CreateProvider().Provider;
        using var scope = provider.CreateScope();
        var accounts = scope.ServiceProvider.GetRequiredService<AccountService>();
        var otp = (FakeOtpService)scope.ServiceProvider.GetRequiredService<IOtpService>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        db.Users.Add(new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "+639171111111",
            PhoneNumber = "+639171111111",
            FullName = "Existing User",
            DateOfBirth = new DateOnly(1994, 1, 1)
        });
        await db.SaveChangesAsync();

        var badPhoneModel = new RegisterViewModel { FullName = "Ana Reyes", DateOfBirth = new DateOnly(1995, 1, 1), PhoneNumber = "12345", Password = "Password1" };
        var dupModel = new RegisterViewModel { FullName = "Duplicate User", DateOfBirth = new DateOnly(1995, 1, 1), PhoneNumber = "0917 111 1111", Password = "Password1" };
        var validModel = new RegisterViewModel { FullName = "  New User  ", DateOfBirth = new DateOnly(1995, 1, 1), PhoneNumber = "0917-222-3333", Password = "Password1" };

        // act
        var badRes = await accounts.StartRegistrationAsync(badPhoneModel);
        var dupRes = await accounts.StartRegistrationAsync(dupModel);
        var validRes = await accounts.StartRegistrationAsync(validModel);

        // assert
        Assert.That(badRes.Pending, Is.Null);
        Assert.That(badRes.ErrorMessage, Is.EqualTo(ErrorMessages.E102));
        Assert.That(dupRes.Pending, Is.Null);
        Assert.That(dupRes.ErrorMessage, Is.EqualTo(ErrorMessages.E103));
        Assert.That(validRes.ErrorMessage, Is.Null);
        Assert.That(validRes.Pending, Is.Not.Null);
        Assert.That(validRes.Pending!.FullName, Is.EqualTo("New User"));
        Assert.That(validRes.Pending.PhoneNumber, Is.EqualTo("+639172223333"));
        Assert.That(validRes.Pending.PasswordHash, Is.Not.EqualTo("Password1"));
        Assert.That(otp.SendCount, Is.EqualTo(1));
        Assert.That(await db.Users.CountAsync(), Is.EqualTo(1));
    }

    [Test]
    public async Task DevelopmentOtpService_AcceptsTestCodeOnlyInDevelopment()
    {
        // arrange
        var devOtp = new DevelopmentOtpService(
            new TestWebHostEnvironment { EnvironmentName = "Development" },
            NullLogger<DevelopmentOtpService>.Instance);

        var prodOtp = new DevelopmentOtpService(
            new TestWebHostEnvironment { EnvironmentName = "Production" },
            NullLogger<DevelopmentOtpService>.Instance);

        // act
        var devValid = await devOtp.VerifyCodeAsync("+639171234567", "123456");
        var devWrong = await devOtp.VerifyCodeAsync("+639171234567", "000000");
        var prodValid = await prodOtp.VerifyCodeAsync("+639171234567", "123456");

        // assert
        Assert.That(devValid, Is.True);
        Assert.That(devWrong, Is.False);
        Assert.That(prodValid, Is.False);
    }

    [Test]
    public async Task GetProfileSummaryAsync_WhenUserExists_ReturnsExpectedProfileFields()
    {
        // arrange
        await using var provider = CreateProvider().Provider;
        using var scope = provider.CreateScope();
        var accounts = scope.ServiceProvider.GetRequiredService<AccountService>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "+639175551234",
            PhoneNumber = "+639175551234",
            FullName = "Elena Torres",
            DateOfBirth = new DateOnly(1996, 8, 15),
            VerificationStatus = VerificationStatus.Verified
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        // act
        var summary = await accounts.GetProfileSummaryAsync(user.Id);

        // assert
        Assert.That(summary, Is.Not.Null);
        Assert.That(summary!.FullName, Is.EqualTo("Elena Torres"));
        Assert.That(summary.PhoneNumber, Is.EqualTo("+639175551234"));
        Assert.That(summary.VerificationStatus, Is.EqualTo(VerificationStatus.Verified));
    }

    [Test]
    public async Task GetProfileSummaryAsync_WhenUserMissing_ReturnsNull()
    {
        // arrange
        await using var provider = CreateProvider().Provider;
        using var scope = provider.CreateScope();
        var accounts = scope.ServiceProvider.GetRequiredService<AccountService>();

        // act
        var summary = await accounts.GetProfileSummaryAsync(Guid.NewGuid());

        // assert
        Assert.That(summary, Is.Null);
    }
}
