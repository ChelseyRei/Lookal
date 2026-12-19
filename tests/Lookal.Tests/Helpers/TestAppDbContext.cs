using Lookal.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Lookal.Tests.Helpers;

// factory helper pra gumawa ng fresh in-memory appdbcontext kada test (wla contamination sa ibang tests)
public sealed class TestAppDbContext : AppDbContext
{
    public TestAppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public static TestAppDbContext CreateInMemory()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: $"lookal_test_{Guid.NewGuid():N}")
            .Options;

        return new TestAppDbContext(options);
    }
}
