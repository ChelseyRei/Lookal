namespace Lookal.Web.Services;

// input dto pag magsesend ng chat message sa loob ng task
public sealed record SendMessageDto(
    Guid RequestId,
    string Body);

// read-only dto ng bawat chat message sa conversation
public sealed record MessageDto(
    Guid Id,
    Guid RequestId,
    Guid SenderId,
    string SenderName,
    string Body,
    DateTime SentAtUtc);
