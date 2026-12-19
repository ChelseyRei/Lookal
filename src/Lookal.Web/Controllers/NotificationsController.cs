using Lookal.Web.Services;
using Lookal.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace Lookal.Web.Controllers;

// abstraction - inotificationservice lng ung kausap dto pra sa notification feed at read status updates
public sealed class NotificationsController : AuthenticatedControllerBase
{
    private readonly INotificationService _notifications;

    public NotificationsController(INotificationService notifications)
    {
        _notifications = notifications;
    }

    // get: /notifications - listahan ng notifications newest-first + unread count
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var items = await _notifications.GetUserNotificationsAsync(CurrentUserId, cancellationToken);
        var unread = await _notifications.GetUnreadCountAsync(CurrentUserId, cancellationToken);

        return View(new NotificationListVm
        {
            UnreadCount = unread,
            Notifications = items
        });
    }

    // post: /notifications/markasread/{id} - mark isang notification as read (may ownership check sa service)
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkAsRead(Guid id, CancellationToken cancellationToken)
    {
        var result = await _notifications.MarkAsReadAsync(id, CurrentUserId, cancellationToken);
        if (!result.Succeeded)
            SetTempDataError(result.Errors);

        return RedirectToAction(nameof(Index));
    }

    // post: /notifications/markallread - mark lahat ng unread notifications ng user as read
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkAllAsRead(CancellationToken cancellationToken)
    {
        var count = await _notifications.MarkAllAsReadAsync(CurrentUserId, cancellationToken);
        TempData["Success"] = count > 0
            ? $"Marked {count} notification(s) as read."
            : "All notifications are already read.";

        return RedirectToAction(nameof(Index));
    }
}
