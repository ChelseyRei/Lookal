using Lookal.Tests.Helpers;
using Lookal.Web.Data;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;

namespace Lookal.Tests.Services;

// nunit tests pra sa verificationservice (e-401 boundary tests, duplicate pending block, file cleanup on db error, at admin notification)
[TestFixture]
public class VerificationServiceTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);

    private static byte[] CreateValidJpegBytes(int totalSize = 1024)
    {
        var bytes = new byte[totalSize];
        bytes[0] = 0xFF;
        bytes[1] = 0xD8;
        bytes[2] = 0xFF;
        return bytes;
    }

    private static byte[] CreateValidPngBytes(int totalSize = 1024)
    {
        var bytes = new byte[totalSize];
        byte[] sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        sig.CopyTo(bytes, 0);
        return bytes;
    }

    private static async Task<ApplicationUser> SeedUserAsync(
        AppDbContext db,
        VerificationStatus verificationStatus = VerificationStatus.None,
        AccountStatus accountStatus = AccountStatus.Active)
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = $"+63917{Random.Shared.Next(1000000, 9999999)}",
            PhoneNumber = $"+63917{Random.Shared.Next(1000000, 9999999)}",
            FullName = "Liza Santos",
            DateOfBirth = new DateOnly(1996, 4, 15),
            VerificationStatus = verificationStatus,
            Status = accountStatus
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private sealed class FailingSaveDbContext : AppDbContext
    {
        public bool FailNextSave { get; set; }

        public FailingSaveDbContext(DbContextOptions<AppDbContext> options) : base(options)
        {
        }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (FailNextSave)
                throw new DbUpdateException("Simulated database failure after file write.");

            return base.SaveChangesAsync(cancellationToken);
        }
    }

    [Test]
    public async Task SubmitVerificationAsync_WithValidJpgAndPngAtExact5MbLimit_SucceedsMarksPendingAndNotifiesAdmins()
    {
        // arrange - eksaktong 5 mb (boundary) na valid jpg at png + active admin
        await using var db = TestAppDbContext.CreateInMemory();
        var adminRole = new IdentityRole<Guid>(DbInitializer.AdminRoleName)
        {
            Id = Guid.NewGuid(),
            NormalizedName = DbInitializer.AdminRoleName.ToUpperInvariant()
        };
        var admin = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "+639170000001",
            PhoneNumber = "+639170000001",
            FullName = "Admin",
            DateOfBirth = new DateOnly(1990, 1, 1),
            Status = AccountStatus.Active
        };
        db.Roles.Add(adminRole);
        db.Users.Add(admin);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = admin.Id, RoleId = adminRole.Id });
        await db.SaveChangesAsync();

        var user = await SeedUserAsync(db);
        var storage = new InMemoryFileStorageService();
        var service = new VerificationService(db, storage, new FixedTimeProvider(BaseUtc));

        var dto = new SubmitVerificationDto(
            IdPhoto: new UploadedFileDto("gov_id.jpg", CreateValidJpegBytes(VerificationService.MaxFileSizeBytes)),
            Selfie: new UploadedFileDto("selfie.png", CreateValidPngBytes(2048)));

        // act
        var result = await service.SubmitVerificationAsync(user.Id, dto);

        // assert
        Assert.That(result.Succeeded, Is.True);
        Assert.That(result.Value!.Status, Is.EqualTo(VerificationStatus.Pending));
        Assert.That(user.VerificationStatus, Is.EqualTo(VerificationStatus.Pending));
        Assert.That(storage.SavedFiles, Has.Count.EqualTo(2));

        var adminNotifs = db.Set<Notification>()
            .Where(n => n.UserId == admin.Id && n.Type == NotificationType.VerificationSubmitted)
            .ToList();
        Assert.That(adminNotifs, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task SubmitVerificationAsync_WhenFileExceeds5MbBy1Byte_ReturnsE401Error()
    {
        // arrange - 5 mb + 1 byte (lagpas sa limit)
        await using var db = TestAppDbContext.CreateInMemory();
        var user = await SeedUserAsync(db);
        var storage = new InMemoryFileStorageService();
        var service = new VerificationService(db, storage, new FixedTimeProvider(BaseUtc));

        var dto = new SubmitVerificationDto(
            IdPhoto: new UploadedFileDto("gov_id.jpg", CreateValidJpegBytes(VerificationService.MaxFileSizeBytes + 1)),
            Selfie: new UploadedFileDto("selfie.png", CreateValidPngBytes(1024)));

        // act
        var result = await service.SubmitVerificationAsync(user.Id, dto);

        // assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Errors[0].Code, Is.EqualTo("E-401"));
        Assert.That(result.Errors[0].Message, Is.EqualTo(TaskErrorMessages.E401));
        Assert.That(storage.SavedFiles, Is.Empty);
    }

    [Test]
    public async Task SubmitVerificationAsync_WhenFakeRenamedJpgOrWrongExtension_ReturnsE401Error()
    {
        // arrange - text file lng na ni-rename to .jpg (dapat mahuli ng magic-byte check)
        await using var db = TestAppDbContext.CreateInMemory();
        var user = await SeedUserAsync(db);
        var storage = new InMemoryFileStorageService();
        var service = new VerificationService(db, storage, new FixedTimeProvider(BaseUtc));

        var fakeJpg = new UploadedFileDto("fake_id.jpg", "this is not a real jpeg"u8.ToArray());
        var wrongExt = new UploadedFileDto("selfie.pdf", CreateValidPngBytes(1024));

        // act
        var resFake = await service.SubmitVerificationAsync(user.Id, new SubmitVerificationDto(fakeJpg, new UploadedFileDto("ok.png", CreateValidPngBytes())));
        var resExt = await service.SubmitVerificationAsync(user.Id, new SubmitVerificationDto(new UploadedFileDto("ok.jpg", CreateValidJpegBytes()), wrongExt));

        // assert
        Assert.That(resFake.Succeeded, Is.False);
        Assert.That(resFake.Errors[0].Code, Is.EqualTo("E-401"));
        Assert.That(resExt.Succeeded, Is.False);
        Assert.That(resExt.Errors[0].Code, Is.EqualTo("E-401"));
    }

    [Test]
    public async Task SubmitVerificationAsync_RejectsDuplicatePendingAlreadyVerifiedAndSuspendedUsers()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var pendingUser = await SeedUserAsync(db, VerificationStatus.None);
        var verifiedUser = await SeedUserAsync(db, VerificationStatus.Verified);
        var suspendedUser = await SeedUserAsync(db, VerificationStatus.None, AccountStatus.Suspended);

        var storage = new InMemoryFileStorageService();
        var service = new VerificationService(db, storage, new FixedTimeProvider(BaseUtc));
        var validDto = new SubmitVerificationDto(
            new UploadedFileDto("id.jpg", CreateValidJpegBytes()),
            new UploadedFileDto("selfie.png", CreateValidPngBytes()));

        var first = await service.SubmitVerificationAsync(pendingUser.Id, validDto);

        // act
        var duplicatePending = await service.SubmitVerificationAsync(pendingUser.Id, validDto);
        var alreadyVerified = await service.SubmitVerificationAsync(verifiedUser.Id, validDto);
        var suspended = await service.SubmitVerificationAsync(suspendedUser.Id, validDto);

        // assert
        Assert.That(first.Succeeded, Is.True);
        Assert.That(duplicatePending.Succeeded, Is.False);
        Assert.That(duplicatePending.Errors[0].Code, Is.EqualTo("ALREADY_PENDING"));
        Assert.That(alreadyVerified.Succeeded, Is.False);
        Assert.That(alreadyVerified.Errors[0].Code, Is.EqualTo("ALREADY_VERIFIED"));
        Assert.That(suspended.Succeeded, Is.False);
        Assert.That(suspended.Errors[0].Code, Is.EqualTo("E-501"));
        Assert.That(storage.SavedFiles, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task SubmitVerificationAsync_WhenDatabaseSaveFails_CleansUpSavedPrivateFiles()
    {
        // arrange
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"fail_verif_{Guid.NewGuid():N}")
            .Options;

        await using var db = new FailingSaveDbContext(options);
        var user = await SeedUserAsync(db);
        var storage = new InMemoryFileStorageService();
        var service = new VerificationService(db, storage, new FixedTimeProvider(BaseUtc));
        db.FailNextSave = true;

        var validDto = new SubmitVerificationDto(
            new UploadedFileDto("id.jpg", CreateValidJpegBytes()),
            new UploadedFileDto("selfie.png", CreateValidPngBytes()));

        // act & assert
        Assert.ThrowsAsync<DbUpdateException>(() => service.SubmitVerificationAsync(user.Id, validDto));
        Assert.That(storage.SavedFiles, Is.Empty);
    }
}
