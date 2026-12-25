using Lookal.Web.Data;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Lookal.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace Lookal.Web.Controllers;

// inheritance + srp + dip - http at viewmodel binding lng dto, nasa irequestservice ung business rules (wla appdbcontext)
public sealed class RequestsController : AuthenticatedControllerBase
{
    private readonly IRequestService _requests;
    private readonly TimeProvider _timeProvider;

    public RequestsController(IRequestService requests, TimeProvider? timeProvider = null)
    {
        _requests = requests;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    [HttpGet]
    public async Task<IActionResult> Index(
        RequestCategory? category = null,
        string? sortBy = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedSort = NormalizeSortBy(sortBy);
        var items = await _requests.GetCommunityFeedAsync(CurrentUserId, category, normalizedSort, cancellationToken);
        var isAdmin = User.IsInRole(DbInitializer.AdminRoleName);
        var showBanner = !isAdmin
            && await _requests.GetUserVerificationStatusAsync(CurrentUserId, cancellationToken) != VerificationStatus.Verified;

        var vm = new RequestFeedVm
        {
            SelectedCategory = category,
            SortBy = normalizedSort,
            ShowVerificationBanner = showBanner,
            Requests = items
        };

        return View(vm);
    }

    private static string NormalizeSortBy(string? sortBy) =>
        sortBy?.Trim().ToLowerInvariant() switch
        {
            "fee" => "fee",
            "newest" => "newest",
            _ => "deadline"
        };

    [HttpGet]
    public async Task<IActionResult> MyRequests(CancellationToken cancellationToken)
    {
        var items = await _requests.GetRequesterRequestsAsync(CurrentUserId, cancellationToken);
        return View(new RequestListVm
        {
            Heading = "My requests",
            Requests = items
        });
    }

    [HttpGet]
    public async Task<IActionResult> MyTasks(CancellationToken cancellationToken)
    {
        var items = await _requests.GetHelperActiveTasksAsync(CurrentUserId, cancellationToken);
        return View(new RequestListVm
        {
            Heading = "My tasks",
            Requests = items
        });
    }

    // nakatago ung exact address at coords sa service kung di pa confirmed ung helper
    [HttpGet]
    public async Task<IActionResult> Details(Guid id, CancellationToken cancellationToken)
    {
        var isAdmin = User.IsInRole(DbInitializer.AdminRoleName);
        var detail = await _requests.GetRequestByIdAsync(id, CurrentUserId, isAdmin, cancellationToken);
        if (detail is null)
            return NotFound();

        var isRequester = detail.RequesterId == CurrentUserId;
        var isAssignedHelper = detail.HelperId.HasValue && detail.HelperId.Value == CurrentUserId;
        var isParticipant = isRequester || isAssignedHelper;
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        var canChat = isParticipant && (
            detail.Status is RequestStatus.Accepted
                or RequestStatus.InProgress
                or RequestStatus.Delivered
                or RequestStatus.AwaitingPayment
                or RequestStatus.Paid
            || (detail.Status == RequestStatus.Completed
                && detail.CompletedAtUtc.HasValue
                && utcNow <= detail.CompletedAtUtc.Value.Add(ChatService.PostCompletionChatWindow)));

        var actorConfirmedPayment = isRequester
            ? detail.RequesterConfirmedPayment
            : detail.HelperConfirmedPayment;

        var canConfirmPayment = isParticipant
            && detail.Status is RequestStatus.Delivered or RequestStatus.AwaitingPayment
            && !actorConfirmedPayment;

        var canSubmitRating = isParticipant
            && detail.Status is RequestStatus.Paid or RequestStatus.Completed
            && !detail.CurrentUserHasRated;

        var vm = new RequestDetailVm
        {
            Request = detail,
            IsRequester = isRequester,
            IsAssignedHelper = isAssignedHelper,
            CanChat = canChat,
            CanConfirmPayment = canConfirmPayment,
            CanSubmitRating = canSubmitRating
        };

        return View(vm);
    }

    [HttpGet]
    public IActionResult Create() => View(new CreateRequestVm());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateRequestVm model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return View(model);

        var dto = new CreateRequestDto(
            model.Title,
            model.Description,
            model.Category,
            model.Lat,
            model.Lng,
            model.DeadlineUtc,
            model.Fee,
            model.ItemBudget,
            model.ExactAddress);

        var result = await _requests.CreateRequestAsync(CurrentUserId, dto, cancellationToken);
        if (!result.Succeeded)
        {
            AddServiceErrorsToModelState(result.Errors);
            return View(model);
        }

        TempData["Success"] = "Your request has been posted.";
        return RedirectToAction(nameof(Details), new { id = result.Value!.Id });
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, CancellationToken cancellationToken)
    {
        var detail = await _requests.GetRequestByIdAsync(id, CurrentUserId, cancellationToken: cancellationToken);
        if (detail is null)
            return NotFound();

        if (detail.RequesterId != CurrentUserId || detail.Status != RequestStatus.Open)
        {
            TempData["Error"] = "Only open requests you created can be edited.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var vm = new EditRequestVm
        {
            Id = detail.Id,
            Title = detail.Title,
            Description = detail.Description,
            Category = detail.Category,
            Lat = detail.Lat,
            Lng = detail.Lng,
            DeadlineUtc = detail.DeadlineUtc,
            Fee = detail.Fee,
            ItemBudget = detail.ItemBudget,
            ExactAddress = detail.ExactAddress
        };

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(EditRequestVm model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return View(model);

        var dto = new CreateRequestDto(
            model.Title,
            model.Description,
            model.Category,
            model.Lat,
            model.Lng,
            model.DeadlineUtc,
            model.Fee,
            model.ItemBudget,
            model.ExactAddress);

        var result = await _requests.UpdateRequestAsync(model.Id, CurrentUserId, dto, cancellationToken);
        if (!result.Succeeded)
        {
            AddServiceErrorsToModelState(result.Errors);
            return View(model);
        }

        TempData["Success"] = "Request updated.";
        return RedirectToAction(nameof(Details), new { id = model.Id });
    }

    // may e-301, e-302, at xmin concurrency check sa service
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Accept(Guid id, CancellationToken cancellationToken)
    {
        var result = await _requests.AcceptRequestAsync(id, CurrentUserId, cancellationToken);
        if (!result.Succeeded)
            SetTempDataError(result.Errors);
        else
            TempData["Success"] = "You offered to help. Waiting for requester confirmation (5 mins).";

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmHelper(Guid id, CancellationToken cancellationToken)
    {
        var result = await _requests.ConfirmHelperAsync(id, CurrentUserId, cancellationToken);
        if (!result.Succeeded)
            SetTempDataError(result.Errors);
        else
            TempData["Success"] = "Helper confirmed. Exact address is now shared and chat is open.";

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeclineHelper(Guid id, CancellationToken cancellationToken)
    {
        var result = await _requests.DeclineHelperAsync(id, CurrentUserId, cancellationToken);
        if (!result.Succeeded)
            SetTempDataError(result.Errors);
        else
            TempData["Success"] = "Helper declined. Your request is open again.";

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Start(Guid id, CancellationToken cancellationToken)
    {
        var result = await _requests.StartTaskAsync(id, CurrentUserId, cancellationToken);
        if (!result.Succeeded)
            SetTempDataError(result.Errors);
        else
            TempData["Success"] = "Task is now in progress.";

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkDelivered(Guid id, CancellationToken cancellationToken)
    {
        var result = await _requests.MarkDeliveredAsync(id, CurrentUserId, cancellationToken);
        if (!result.Succeeded)
            SetTempDataError(result.Errors);
        else
            TempData["Success"] = "Marked as delivered. Waiting for requester confirmation.";

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmDelivery(Guid id, CancellationToken cancellationToken)
    {
        var result = await _requests.ConfirmDeliveryAsync(id, CurrentUserId, cancellationToken);
        if (!result.Succeeded)
            SetTempDataError(result.Errors);
        else
            TempData["Success"] = "Delivery confirmed. Please settle and confirm cash payment.";

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken cancellationToken)
    {
        var result = await _requests.CancelRequestAsync(id, CurrentUserId, cancellationToken);
        if (!result.Succeeded)
            SetTempDataError(result.Errors);
        else
            TempData["Success"] = "Request cancelled.";

        return RedirectToAction(nameof(Details), new { id });
    }
}
