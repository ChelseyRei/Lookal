using Lookal.Web.Models;

namespace Lookal.Web.Services;

// input dto pag magsusubmit ng safety/abuse report sa isang user o request
public sealed record SubmitReportDto(
    ReportTargetType TargetType,
    Guid TargetId,
    string Reason,
    string? Note = null);

// read-only dto ng naisave na report
public sealed record ReportDto(
    Guid Id,
    Guid ReporterId,
    ReportTargetType TargetType,
    Guid TargetId,
    string Reason,
    string? Note,
    ReportStatus Status,
    Guid? HandledById,
    DateTime CreatedAtUtc,
    DateTime? ResolvedAtUtc,
    string? ResolutionNote = null);

// read-only dto ng naka-block na account pra sa blocked users list
public sealed record BlockedUserDto(
    Guid BlockedUserId,
    string FullName,
    DateTime BlockedAtUtc);
