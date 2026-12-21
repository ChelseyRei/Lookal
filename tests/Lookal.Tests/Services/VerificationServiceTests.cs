using Lookal.Tests.Helpers;
using Lookal.Web.Models;
using Lookal.Web.Services;
using NUnit.Framework;

namespace Lookal.Tests.Services;

// nunit tests pra sa verificationservice (e-401 boundary tests: valid jpg/png <= 5 mb vs > 5 mb at fake file headers)
[TestFixture]
public class VerificationServiceTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);

    // helpers pra gumawa ng totoong jpeg at png magic-byte headers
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

    private static async Task<ApplicationUser> SeedUserAsync(TestAppDbContext db)
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "+639171234567",
            PhoneNumber = "+639171234567",
            FullName = "Liza Santos",
            DateOfBirth = new DateOnly(1996, 4, 15)
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    [Test]
    public async Task SubmitVerificationAsync_WithValidJpgAndPngAtExact5MbLimit_SucceedsAndMarksUserPending()
    {
        // arrange - eksaktong 5 mb (boundary) na valid jpg at png
        await using var db = TestAppDbContext.CreateInMemory();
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
}
