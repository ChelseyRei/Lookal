using Lookal.Tests.Helpers;
using Lookal.Web.Models;
using Lookal.Web.Services;
using NUnit.Framework;

namespace Lookal.Tests.Services;

// nunit tests pra sa notificationservice (unread count, mark as read, at ownership check)
[TestFixture]
public class NotificationServiceTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);

    [Test]
    public async Task CreateAndMarkAsRead_UpdatesUnreadCountAndReturnsNewestFirst()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var clock = new FixedTimeProvider(BaseUtc);
        var service = new NotificationService(db, clock);
        var userId = Guid.NewGuid();

        var n1 = await service.CreateNotificationAsync(userId, NotificationType.HelperOffered, "Helper offered");
        clock.Advance(TimeSpan.FromMinutes(5));
        var n2 = await service.CreateNotificationAsync(userId, NotificationType.HelperConfirmed, "Helper confirmed");

        // act
        var unreadBefore = await service.GetUnreadCountAsync(userId);
        var list = await service.GetUserNotificationsAsync(userId);
        var markResult = await service.MarkAsReadAsync(n1.Id, userId);
        var unreadAfter = await service.GetUnreadCountAsync(userId);

        // assert - newest-first order at nabawasan ung unread count
        Assert.That(unreadBefore, Is.EqualTo(2));
        Assert.That(list[0].Id, Is.EqualTo(n2.Id));
        Assert.That(list[1].Id, Is.EqualTo(n1.Id));
        Assert.That(markResult.Succeeded, Is.True);
        Assert.That(unreadAfter, Is.EqualTo(1));
    }

    [Test]
    public async Task MarkAsReadAsync_WhenDifferentUserTriesToMark_ReturnsForbidden()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new NotificationService(db, new FixedTimeProvider(BaseUtc));
        var ownerId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        var notification = await service.CreateNotificationAsync(ownerId, NotificationType.TaskStarted, "Task started");

        // act
        var result = await service.MarkAsReadAsync(notification.Id, otherUserId);

        // assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Errors[0].Code, Is.EqualTo("FORBIDDEN"));
    }

    [Test]
    public async Task MarkAllAsReadAsync_MarksAllUnreadNotificationsForUser()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new NotificationService(db, new FixedTimeProvider(BaseUtc));
        var userId = Guid.NewGuid();

        await service.CreateNotificationAsync(userId, NotificationType.TaskDelivered, "Delivered");
        await service.CreateNotificationAsync(userId, NotificationType.PaymentConfirmed, "Paid");

        // act
        var updatedCount = await service.MarkAllAsReadAsync(userId);
        var unreadAfter = await service.GetUnreadCountAsync(userId);

        // assert
        Assert.That(updatedCount, Is.EqualTo(2));
        Assert.That(unreadAfter, Is.EqualTo(0));
    }

    [Test]
    public async Task CreateNotificationAsync_PersistsRequestIdWhenSuppliedAndNullWhenOmitted()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var clock = new FixedTimeProvider(BaseUtc);
        var service = new NotificationService(db, clock);
        var userId = Guid.NewGuid();
        var requestId = Guid.NewGuid();

        // act
        var withRequest = await service.CreateNotificationAsync(
            userId,
            NotificationType.HelperOffered,
            "Helper offered",
            requestId: requestId);

        clock.Advance(TimeSpan.FromMinutes(1));
        var withoutRequest = await service.CreateNotificationAsync(
            userId,
            NotificationType.VerificationUpdated,
            "ID verified");

        var list = await service.GetUserNotificationsAsync(userId);

        // assert
        Assert.That(withRequest.RequestId, Is.EqualTo(requestId));
        Assert.That(withoutRequest.RequestId, Is.Null);
        Assert.That(list.First(n => n.Id == withRequest.Id).RequestId, Is.EqualTo(requestId));
        Assert.That(list.First(n => n.Id == withoutRequest.Id).RequestId, Is.Null);
    }
}
