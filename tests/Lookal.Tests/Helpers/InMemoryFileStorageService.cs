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

    public Task<byte[]?> ReadPrivateFileAsync(
        string relativePath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            return Task.FromResult<byte[]?>(null);

        var match = SavedFiles.FirstOrDefault(f =>
            string.Equals(f.Path, relativePath, StringComparison.OrdinalIgnoreCase));

        return Task.FromResult<byte[]?>(match.Content);
    }

    public Task DeletePrivateFileAsync(
        string relativePath,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(relativePath))
        {
            SavedFiles.RemoveAll(f =>
                string.Equals(f.Path, relativePath, StringComparison.OrdinalIgnoreCase));
        }

        return Task.CompletedTask;
    }
}
