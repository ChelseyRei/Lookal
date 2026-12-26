using Lookal.Web.Data;
using Lookal.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace Lookal.Web.Services.Moderation;

// polymorphism - handler pra sa dismiss action (wla penalty, resolve lng ung report as dismissed + log resolution note)
public sealed class DismissModerationHandler : IModerationActionHandler
{
    public ReportStatus Action => ReportStatus.Dismissed;

    public Task<ServiceResult> ExecuteAsync(
        Report report,
        Guid adminUserId,
        string? adminNote,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        report.Resolve(adminUserId, ReportStatus.Dismissed, utcNow, adminNote);
        return Task.FromResult(ServiceResult.Ok());
    }
}

// polymorphism - handler pra sa warn action (nagpapadala ng accountwarning notification sa reported user)
public sealed class WarnModerationHandler : IModerationActionHandler
{
    private readonly AppDbContext _db;

    public WarnModerationHandler(AppDbContext db)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
    }

    public ReportStatus Action => ReportStatus.Warned;

    public async Task<ServiceResult> ExecuteAsync(
        Report report,
        Guid adminUserId,
        string? adminNote,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        var targetUserId = await ModerationTargetResolver.ResolveTargetUserIdAsync(_db, report, cancellationToken);
        if (targetUserId is null)
            return ServiceResult.Fail("NOT_FOUND", string.Empty, "Reported user could not be found.");

        var warningBody = string.IsNullOrWhiteSpace(adminNote)
            ? $"Warning: your account received a community policy warning ({report.Reason})."
            : $"Warning: {adminNote.Trim()}";

        _db.Set<Notification>().Add(new Notification(targetUserId.Value, NotificationType.AccountWarning, warningBody, utcNow));
        report.Resolve(adminUserId, ReportStatus.Warned, utcNow, adminNote);

        return ServiceResult.Ok();
    }
}

// polymorphism - handler pra sa suspend action (siniset ung applicationuser.status = suspended, bawal i-suspend ung admin)
public sealed class SuspendModerationHandler : IModerationActionHandler
{
    private readonly AppDbContext _db;

    public SuspendModerationHandler(AppDbContext db)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
    }

    public ReportStatus Action => ReportStatus.Suspended;

    public async Task<ServiceResult> ExecuteAsync(
        Report report,
        Guid adminUserId,
        string? adminNote,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        var targetUserId = await ModerationTargetResolver.ResolveTargetUserIdAsync(_db, report, cancellationToken);
        if (targetUserId is null)
            return ServiceResult.Fail("NOT_FOUND", string.Empty, "Reported user could not be found.");

        if (targetUserId.Value == adminUserId ||
            await AdminRoleChecker.IsAdminAsync(_db, targetUserId.Value, cancellationToken))
        {
            return ServiceResult.Fail("FORBIDDEN", string.Empty, "Administrator accounts cannot be suspended.");
        }

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == targetUserId.Value, cancellationToken);
        if (user is null)
            return ServiceResult.Fail("NOT_FOUND", string.Empty, "Reported user account was not found.");

        user.Status = AccountStatus.Suspended;

        var notice = string.IsNullOrWhiteSpace(adminNote)
            ? TaskErrorMessages.E501
            : $"Your account has been suspended: {adminNote.Trim()}";

        _db.Set<Notification>().Add(new Notification(user.Id, NotificationType.AccountWarning, notice, utcNow));
        report.Resolve(adminUserId, ReportStatus.Suspended, utcNow, adminNote);

        return ServiceResult.Ok();
    }
}

// polymorphism - handler pra sa remove action (cinacancel/tinatago ung nireport na errandrequest + notify requester at assigned helper)
public sealed class RemoveModerationHandler : IModerationActionHandler
{
    private readonly AppDbContext _db;

    public RemoveModerationHandler(AppDbContext db)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
    }

    public ReportStatus Action => ReportStatus.Removed;

    public async Task<ServiceResult> ExecuteAsync(
        Report report,
        Guid adminUserId,
        string? adminNote,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        if (report.TargetType != ReportTargetType.Request)
            return ServiceResult.Fail("INVALID_ACTION", string.Empty, "Remove action applies only to reported requests.");

        var request = await _db.Set<ErrandRequest>()
            .FirstOrDefaultAsync(r => r.Id == report.TargetId, cancellationToken);

        if (request is null)
            return ServiceResult.Fail("NOT_FOUND", string.Empty, "Reported request was not found.");

        try
        {
            // encapsulation - dadaan sa removebyadmin() method ng errandrequest
            request.RemoveByAdmin();
        }
        catch (InvalidOperationException ex)
        {
            return ServiceResult.Fail("INVALID_STATUS", string.Empty, ex.Message);
        }

        var requesterBody = string.IsNullOrWhiteSpace(adminNote)
            ? $"Your request \"{request.Title}\" was removed by an admin ({report.Reason})."
            : $"Your request \"{request.Title}\" was removed: {adminNote.Trim()}";

        _db.Set<Notification>().Add(new Notification(request.RequesterId, NotificationType.TaskCancelled, requesterBody, utcNow, request.Id));

        if (request.HelperId.HasValue)
        {
            var helperBody = $"Task \"{request.Title}\" was removed by an administrator.";
            _db.Set<Notification>().Add(new Notification(request.HelperId.Value, NotificationType.TaskCancelled, helperBody, utcNow, request.Id));
        }

        report.Resolve(adminUserId, ReportStatus.Removed, utcNow, adminNote);

        return ServiceResult.Ok();
    }
}

// helper pra malaman ung target user id kahit user, request, o message ung nireport
internal static class ModerationTargetResolver
{
    public static async Task<Guid?> ResolveTargetUserIdAsync(
        AppDbContext db,
        Report report,
        CancellationToken cancellationToken)
    {
        if (report.TargetType == ReportTargetType.User)
            return report.TargetId;

        if (report.TargetType == ReportTargetType.Request)
        {
            return await db.Set<ErrandRequest>()
                .AsNoTracking()
                .Where(r => r.Id == report.TargetId)
                .Select(r => (Guid?)r.RequesterId)
                .FirstOrDefaultAsync(cancellationToken);
        }

        // pag chat message ung nireport, ung senderid ng message ung target user ng warn/suspend
        if (report.TargetType == ReportTargetType.Message)
        {
            return await db.Set<Message>()
                .AsNoTracking()
                .Where(m => m.Id == report.TargetId)
                .Select(m => (Guid?)m.SenderId)
                .FirstOrDefaultAsync(cancellationToken);
        }

        return null;
    }
}
