namespace Lookal.Web.Services;

// polymorphism - local disk implementation ng ifilestorageservice
// naka-save sa labas ng wwwroot (app_data/private-uploads) pra di basta basta ma-access publicly ung government id
public sealed class LocalPrivateFileStorageService : IFileStorageService
{
    private readonly string _contentRootPath;
    private readonly string _basePrivateDirectory;

    public LocalPrivateFileStorageService(IWebHostEnvironment environment)
        : this(environment?.ContentRootPath ?? throw new ArgumentNullException(nameof(environment)))
    {
    }

    internal LocalPrivateFileStorageService(string contentRootPath)
    {
        if (string.IsNullOrWhiteSpace(contentRootPath))
            throw new ArgumentException("Content root path is required.", nameof(contentRootPath));

        _contentRootPath = Path.GetFullPath(contentRootPath);
        _basePrivateDirectory = Path.GetFullPath(Path.Combine(_contentRootPath, "App_Data", "private-uploads"));
    }

    public async Task<string> SavePrivateFileAsync(
        string subFolder,
        string fileExtension,
        byte[] content,
        CancellationToken cancellationToken = default)
    {
        var safeFolder = Path.GetFileName((subFolder ?? string.Empty).Trim());
        if (string.IsNullOrWhiteSpace(safeFolder) || safeFolder is "." or "..")
            throw new ArgumentException("A valid storage subfolder is required.", nameof(subFolder));

        var targetDir = Path.Combine(_basePrivateDirectory, safeFolder);
        Directory.CreateDirectory(targetDir);

        // random guid filename pra iwas path traversal at filename collision
        var fileName = $"{Guid.NewGuid():N}{fileExtension.ToLowerInvariant()}";
        var fullPath = Path.Combine(targetDir, fileName);

        await File.WriteAllBytesAsync(fullPath, content, cancellationToken);

        // relative private path lng ung ibabalik pra naka-store nang malinis sa db
        return Path.Combine("App_Data", "private-uploads", safeFolder, fileName);
    }

    public async Task<byte[]?> ReadPrivateFileAsync(
        string relativePath,
        CancellationToken cancellationToken = default)
    {
        var fullPath = ResolveSafePrivatePath(relativePath);
        if (fullPath is null || !File.Exists(fullPath))
            return null;

        return await File.ReadAllBytesAsync(fullPath, cancellationToken);
    }

    public Task DeletePrivateFileAsync(
        string relativePath,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var fullPath = ResolveSafePrivatePath(relativePath);
        if (fullPath is not null && File.Exists(fullPath))
            File.Delete(fullPath);

        return Task.CompletedTask;
    }

    private string? ResolveSafePrivatePath(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
            return null;

        var normalized = relativePath
            .Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar);

        if (Path.IsPathRooted(normalized))
            return null;

        var fullPath = Path.GetFullPath(Path.Combine(_contentRootPath, normalized));
        var basePrefix = _basePrivateDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? _basePrivateDirectory
            : _basePrivateDirectory + Path.DirectorySeparatorChar;

        return fullPath.StartsWith(basePrefix, StringComparison.OrdinalIgnoreCase)
            ? fullPath
            : null;
    }
}
