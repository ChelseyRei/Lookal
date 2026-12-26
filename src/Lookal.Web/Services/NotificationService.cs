using Lookal.Web.Data;
using Lookal.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace Lookal.Web.Services;

// implementation ng inotificationservice - gumagawa at nagbabasa ng in-app notifications ng user
public sealed class NotificationService : INotificationService
{
    private readonly AppDbContext _db;
    private readonly TimeProvider _timeProvider;

    public NotificationService(AppDbContext db, TimeProvider? timeProvider = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    // gagawa ng bagong notification gamit ung utc time mula sa timeprovider
    public async Task<NotificationDto> CreateNotificationAsync(
        Guid userId,
        NotificationType type,
        string body,
        Guid? requestId = null,
        CancellationToken cancellationToken = default)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var notification = new Notification(userId, type, body, utcNow, requestId);

        _db.Set<Notification>().Add(notification);
        await _db.SaveChangesAsync(cancellationToken);

        return new NotificationDto(
            notification.Id,
            notification.UserId,
            notification.Type,
            notification.Body,
            notification.IsRead,
            notification.CreatedAtUtc,
            notification.RequestId);
    }

    // kinukuha lahat ng notifications ng user newest-first (asnotracking kasi read-only lng)
    public async Task<IReadOnlyList<NotificationDto>> GetUserNotificationsAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return await _db.Set<Notification>()
            .AsNoTracking()
            .Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAtUtc)
            .Select(n => new NotificationDto(
                n.Id,
                n.UserId,
                n.Type,
                n.Body,
                n.IsRead,
                n.CreatedAtUtc,
                n.RequestId))
            .ToListAsync(cancellationToken);
    }

    // bilang ng mga unread notifications (asnotracking pra mabilis)
    public async Task<int> GetUnreadCountAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return await _db.Set<Notification>()
            .AsNoTracking()
            .CountAsync(n => n.UserId == userId && !n.IsRead, cancellationToken);
    }

    // mark single notification as read - may ownership check pra di mabasa ng ibang user
    public async Task<ServiceResult> MarkAsReadAsync(
        Guid notificationId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var notification = await _db.Set<Notification>()
            .FirstOrDefaultAsync(n => n.Id == notificationId, cancellationToken);

        if (notification is null)
            return ServiceResult.Fail("NOT_FOUND", string.Empty, "Notification was not found.");

        if (notification.UserId != userId)
            return ServiceResult.Fail("FORBIDDEN", string.Empty, "You cannot modify another user's notification.");

        // encapsulation - gamit ung markasread() method ng entity imbes na direct setter
        notification.MarkAsRead();
        await _db.SaveChangesAsync(cancellationToken);

        return ServiceResult.Ok();
    }

    // mark lahat ng unread notifications ng user as read
    public async Task<int> MarkAllAsReadAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var unread = await _db.Set<Notification>()
            .Where(n => n.UserId == userId && !n.IsRead)
            .ToListAsync(cancellationToken);

        foreach (var item in unread)
            item.MarkAsRead();

        if (unread.Count > 0)
            await _db.SaveChangesAsync(cancellationToken);

        return unread.Count;
    }
}
