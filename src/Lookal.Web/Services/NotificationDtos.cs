using Lookal.Web.Models;

namespace Lookal.Web.Services;

// read-only dto ng bawat in-app notification ng user
public sealed record NotificationDto(
    Guid Id,
    Guid UserId,
    NotificationType Type,
    string Body,
    bool IsRead,
    DateTime CreatedAtUtc,
    Guid? RequestId = null);
