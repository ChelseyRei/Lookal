using Lookal.Tests.Helpers;
using Lookal.Web.Data;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Lookal.Web.Services.Validation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using NUnit.Framework;

namespace Lookal.Tests.Integration;

// relational npgsql schema & concurrency verification tests
// chinecheck ung totoong compiled npgsql relational model (xmin tokens, timestamptz, unique filters, at check constraints)
// at tatakbo din laban sa live postgresql pag naka-set ung LOOKAL_TEST_POSTGRES_CONN
[TestFixture]
public class PostgresConcurrencyIntegrationTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 20, 8, 0, 0, DateTimeKind.Utc);

    [Test]
    public async Task NpgsqlRelationalModel_ConfiguresXminConcurrencyTimestamptzUniqueIndexesAndCheckConstraints()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=lookal_relational_metadata_check;Username=postgres;Password=unused")
            .Options;

        await using var db = new AppDbContext(options);
        var model = db.GetService<IDesignTimeModel>().Model;

        // 1. xmin optimistic concurrency tokens on Requests and Transactions
        var requestEntity = model.FindEntityType(typeof(ErrandRequest))!;
        var txEntity = model.FindEntityType(typeof(Transaction))!;

        var requestXmin = requestEntity.FindProperty("xmin");
        var txXmin = txEntity.FindProperty("xmin");

        Assert.That(requestXmin, Is.Not.Null);
        Assert.That(requestXmin!.IsConcurrencyToken, Is.True);
        Assert.That(requestXmin.ValueGenerated, Is.EqualTo(ValueGenerated.OnAddOrUpdate));

        Assert.That(txXmin, Is.Not.Null);
        Assert.That(txXmin!.IsConcurrencyToken, Is.True);
        Assert.That(txXmin.ValueGenerated, Is.EqualTo(ValueGenerated.OnAddOrUpdate));

        // 2. Global UTC timestamp with time zone convention on all DateTime columns
        var dateTimeProps = model.GetEntityTypes()
            .SelectMany(e => e.GetProperties())
            .Where(p => p.ClrType == typeof(DateTime) || p.ClrType == typeof(DateTime?))
            .ToList();

        Assert.That(dateTimeProps, Is.Not.Empty);
        foreach (var prop in dateTimeProps)
        {
            Assert.That(prop.GetColumnType(), Is.EqualTo("timestamp with time zone"),
                $"Expected timestamptz on {prop.DeclaringType.DisplayName()}.{prop.Name}");
        }

        // 3. Partial unique index on open Reports + Comment max length 300 on Ratings
        var reportEntity = model.FindEntityType(typeof(Report))!;
        var openReportUniqueIdx = reportEntity.GetIndexes()
            .FirstOrDefault(i => i.IsUnique && i.GetFilter() == "\"Status\" = 0");
        Assert.That(openReportUniqueIdx, Is.Not.Null);

        var ratingEntity = model.FindEntityType(typeof(Rating))!;
        Assert.That(ratingEntity.FindProperty(nameof(Rating.Comment))!.GetMaxLength(), Is.EqualTo(300));

        // 4. All 8 PostgreSQL CHECK constraints configured across domain tables
        var checkConstraintNames = model.GetEntityTypes()
            .SelectMany(e => e.GetCheckConstraints())
            .Select(c => c.Name)
            .Distinct()
            .ToList();

        Assert.That(checkConstraintNames, Is.SupersetOf(new[]
        {
            "CK_Communities_RadiusKm_Positive",
            "CK_Requests_Fee_Min",
            "CK_Requests_ItemBudget_NonNegative",
            "CK_Requests_NoSelfHelper",
            "CK_Ratings_Stars_Range",
            "CK_Ratings_NoSelfRate",
            "CK_Transactions_Amount_Min",
            "CK_Blocks_NoSelfBlock"
        }));

        // Optional live PostgreSQL concurrency race if LOOKAL_TEST_POSTGRES_CONN is provided
        var connString = Environment.GetEnvironmentVariable("LOOKAL_TEST_POSTGRES_CONN");
        if (!string.IsNullOrWhiteSpace(connString))
            await VerifyLivePostgresXminRaceAsync(connString);
    }

    private static async Task VerifyLivePostgresXminRaceAsync(string connString)
    {
        DbContextOptions<AppDbContext> BuildOptions() =>
            new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connString).Options;

        await using (var setupDb = new AppDbContext(BuildOptions()))
        {
            await setupDb.Database.EnsureDeletedAsync();
            await setupDb.Database.MigrateAsync();
        }

        Guid requestId;
        Guid helper1Id;
        Guid helper2Id;

        await using (var seedDb = new AppDbContext(BuildOptions()))
        {
            var comm = new Community("Postgres Area", 14.60, 121.00, 2.5, "PG-01", BaseUtc);
            var requester = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639170001111", PhoneNumber = "+639170001111", FullName = "Requester", CommunityId = comm.Id, DateOfBirth = new DateOnly(1995, 1, 1) };
            var h1 = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639170002222", PhoneNumber = "+639170002222", FullName = "Helper 1", CommunityId = comm.Id, VerificationStatus = VerificationStatus.Verified, DateOfBirth = new DateOnly(1995, 1, 1) };
            var h2 = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639170003333", PhoneNumber = "+639170003333", FullName = "Helper 2", CommunityId = comm.Id, VerificationStatus = VerificationStatus.Verified, DateOfBirth = new DateOnly(1995, 1, 1) };
            var req = new ErrandRequest(requester.Id, comm.Id, "Concurrent Pickup", "Details", RequestCategory.Pickup, 14.60, 121.00, BaseUtc.AddHours(3), 60m, createdAtUtc: BaseUtc);

            seedDb.Communities.Add(comm);
            seedDb.Users.AddRange(requester, h1, h2);
            seedDb.Requests.Add(req);
            await seedDb.SaveChangesAsync();

            requestId = req.Id;
            helper1Id = h1.Id;
            helper2Id = h2.Id;
        }

        var clock = new FixedTimeProvider(BaseUtc.AddMinutes(5));

        await using var db1 = new AppDbContext(BuildOptions());
        await using var db2 = new AppDbContext(BuildOptions());
        var svc1 = new RequestService(db1, new RequestValidator(Array.Empty<ITaskValidationRule>(), clock), clock);
        var svc2 = new RequestService(db2, new RequestValidator(Array.Empty<ITaskValidationRule>(), clock), clock);

        var results = await Task.WhenAll(
            svc1.AcceptRequestAsync(requestId, helper1Id),
            svc2.AcceptRequestAsync(requestId, helper2Id));

        Assert.That(results.Count(r => r.Succeeded), Is.EqualTo(1));
        Assert.That(results.Count(r => !r.Succeeded && r.Errors[0].Code == "E-303"), Is.EqualTo(1));
    }
}
