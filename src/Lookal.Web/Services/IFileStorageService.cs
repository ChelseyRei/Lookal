namespace Lookal.Web.Services;

// abstraction + polymorphism + dip - interface ng private file storage
// pwedeng palitan ng local disk, cloud storage, o in-memory fake sa tests nang di ginagalaw ung verificationservice
public interface IFileStorageService
{
    Task<string> SavePrivateFileAsync(
        string subFolder,
        string fileExtension,
        byte[] content,
        CancellationToken cancellationToken = default);

    Task<byte[]?> ReadPrivateFileAsync(
        string relativePath,
        CancellationToken cancellationToken = default);

    Task DeletePrivateFileAsync(
        string relativePath,
        CancellationToken cancellationToken = default);
}
