using Lookal.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Lookal.Tests.Helpers;

// inheritance - test-only subclass ng appdbcontext pra ma-apply lahat ng entity configurations sa in-memory db
// nang di ginagalaw ung appdbcontext.cs ng teammates
public sealed class TestAppDbContext : AppDbContext
{
    public TestAppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }

    // factory helper - gumagawa ng fresh in-memory db kada test pra wla contamination sa ibang tests
    public static TestAppDbContext CreateInMemory()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: $"lookal_test_{Guid.NewGuid():N}")
            .Options;

        return new TestAppDbContext(options);
    }
}
