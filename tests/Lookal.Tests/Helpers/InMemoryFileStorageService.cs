using Lookal.Web.Services;

namespace Lookal.Tests.Helpers;

// polymorphism - in-memory fake implementation ng ifilestorageservice pra sa unit tests (di nagsusulat sa totoong disk)
public sealed class InMemoryFileStorageService : IFileStorageService
{
    public List<(string Path, byte[] Content)> SavedFiles { get; } = new();

    public Task<string> SavePrivateFileAsync(
        string subFolder,
        string fileExtension,
        byte[] content,
        CancellationToken cancellationToken = default)
    {
        var path = $"private/{subFolder}/{Guid.NewGuid():N}{fileExtension}";
        SavedFiles.Add((path, content));
        return Task.FromResult(path);
    }
}
