using Lookal.Web.Services;

namespace Lookal.Web.ViewModels;

// viewmodel pra sa notifications list at unread badge count (notifications/index)
public sealed class NotificationListVm
{
    public int UnreadCount { get; set; }
    public IReadOnlyList<NotificationDto> Notifications { get; set; } = Array.Empty<NotificationDto>();
}
