using Microsoft.AspNetCore.Hosting;

namespace Lookal.Web.Services;

// polymorphism - local disk implementation ng ifilestorageservice
// naka-save sa labas ng wwwroot (app_data/private-uploads) pra di basta basta ma-access publicly ung government id
public sealed class LocalPrivateFileStorageService : IFileStorageService
{
    private readonly string _basePrivateDirectory;

    public LocalPrivateFileStorageService(IWebHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        _basePrivateDirectory = Path.Combine(environment.ContentRootPath, "App_Data", "private-uploads");
    }

    public async Task<string> SavePrivateFileAsync(
        string subFolder,
        string fileExtension,
        byte[] content,
        CancellationToken cancellationToken = default)
    {
        var safeFolder = Path.GetFileName(subFolder.Trim());
        var targetDir = Path.Combine(_basePrivateDirectory, safeFolder);
        Directory.CreateDirectory(targetDir);

        // random guid filename pra iwas path traversal at filename collision
        var fileName = $"{Guid.NewGuid():N}{fileExtension.ToLowerInvariant()}";
        var fullPath = Path.Combine(targetDir, fileName);

        await File.WriteAllBytesAsync(fullPath, content, cancellationToken);

        // relative private path lng ung ibabalik pra naka-store nang malinis sa db
        return Path.Combine("App_Data", "private-uploads", safeFolder, fileName);
    }
}
