using Lookal.Web.Models;

namespace Lookal.Web.Services;

// abstraction - interface pra sa in-app notifications, nakatago sa loob ung ef core logic
public interface INotificationService
{
    Task<NotificationDto> CreateNotificationAsync(
        Guid userId,
        NotificationType type,
        string body,
        Guid? requestId = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NotificationDto>> GetUserNotificationsAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<int> GetUnreadCountAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult> MarkAsReadAsync(
        Guid notificationId,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<int> MarkAllAsReadAsync(
        Guid userId,
        CancellationToken cancellationToken = default);
}
