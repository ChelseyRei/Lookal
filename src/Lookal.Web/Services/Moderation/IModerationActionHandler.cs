using Lookal.Web.Models;

namespace Lookal.Web.Services.Moderation;

// abstraction + polymorphism - kontrata pra sa bawat moderation action ng admin (dismiss, warn, suspend, remove)
// imbes na mahabang switch/if-else sa adminservice, bawat action may sariling handler class
public interface IModerationActionHandler
{
    ReportStatus Action { get; }

    Task<ServiceResult> ExecuteAsync(
        Report report,
        Guid adminUserId,
        string? adminNote,
        DateTime utcNow,
        CancellationToken cancellationToken = default);
}
