using Lookal.Web.Models;

namespace Lookal.Web.Services;

// shared helper pra sa feed sort normalization (deadline, fee, newest)
public static class RequestFeedSort
{
    public const string Deadline = "deadline";
    public const string Fee = "fee";
    public const string Newest = "newest";

    public static string Normalize(string? sortBy) =>
        sortBy?.Trim().ToLowerInvariant() switch
        {
            Fee => Fee,
            Newest => Newest,
            _ => Deadline
        };
}

// input dto pag gagawa ng bagong errand request
public sealed record CreateRequestDto(
    string Title,
    string Description,
    RequestCategory Category,
    double Lat,
    double Lng,
    DateTime DeadlineUtc,
    decimal Fee,
    decimal? ItemBudget = null,
    string? ExactAddress = null);

// summary dto pra sa community feed - sadyang wla ung exactaddress dto pra sa privacy ng requester
public sealed record RequestSummaryDto(
    Guid Id,
    Guid RequesterId,
    string RequesterName,
    Guid CommunityId,
    string Title,
    RequestCategory Category,
    double Lat,
    double Lng,
    DateTime DeadlineUtc,
    decimal Fee,
    decimal? ItemBudget,
    RequestStatus Status,
    DateTime CreatedAtUtc);

// detail dto - lalabas lng ung exactaddress pag pinayagan ng canviewexactaddress(), kasama action eligibility flags
public sealed record RequestDetailDto(
    Guid Id,
    Guid RequesterId,
    string RequesterName,
    Guid? HelperId,
    string? HelperName,
    Guid CommunityId,
    string Title,
    string Description,
    RequestCategory Category,
    double Lat,
    double Lng,
    string? ExactAddress,
    DateTime DeadlineUtc,
    decimal Fee,
    decimal? ItemBudget,
    RequestStatus Status,
    DateTime? AcceptedAtUtc,
    DateTime? ConfirmedAtUtc,
    DateTime? DeliveredAtUtc,
    DateTime? CompletedAtUtc,
    DateTime CreatedAtUtc,
    bool RequesterConfirmedPayment = false,
    bool HelperConfirmedPayment = false,
    bool IsPaymentFullyConfirmed = false,
    bool CurrentUserHasRated = false,
    bool CanChat = false,
    bool CanConfirmPayment = false,
    bool CanSubmitRating = false);

public sealed record TaskValidationError(
    string Code,
    string Field,
    string Message);

// standard result wrapper ng service pra malinis na maibalik ung success o listahan ng errors sa controller
public sealed record ServiceResult(
    bool Succeeded,
    IReadOnlyList<TaskValidationError> Errors)
{
    public static ServiceResult Ok() => new(true, Array.Empty<TaskValidationError>());

    public static ServiceResult Fail(string code, string field, string message) =>
        new(false, new[] { new TaskValidationError(code, field, message) });

    public static ServiceResult Fail(IReadOnlyList<TaskValidationError> errors) =>
        new(false, errors);
}

public sealed record ServiceResult<T>(
    bool Succeeded,
    T? Value,
    IReadOnlyList<TaskValidationError> Errors)
{
    public static ServiceResult<T> Ok(T value) => new(true, value, Array.Empty<TaskValidationError>());

    public static ServiceResult<T> Fail(string code, string field, string message) =>
        new(false, default, new[] { new TaskValidationError(code, field, message) });

    public static ServiceResult<T> Fail(IReadOnlyList<TaskValidationError> errors) =>
        new(false, default, errors);
}
