namespace Lookal.Web.Services;

// abstraction - interface pra sa task chat, naka-hide sa loob ung access checks at 24-hour window logic
public interface IChatService
{
    Task<ServiceResult<MessageDto>> SendMessageAsync(
        Guid senderId,
        SendMessageDto dto,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<IReadOnlyList<MessageDto>>> GetMessagesAsync(
        Guid requestId,
        Guid viewerUserId,
        CancellationToken cancellationToken = default);

    // admin read-only view - pwede lng buksan pag may open report na konektado sa task o participants
    Task<ServiceResult<IReadOnlyList<MessageDto>>> GetMessagesForAdminAsync(
        Guid requestId,
        Guid adminUserId,
        CancellationToken cancellationToken = default);
}
