using Lookal.Web.Models;
using Lookal.Web.Services;
using Lookal.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace Lookal.Web.Controllers;

// inheritance + abstraction - nagmamana sa authenticatedcontrollerbase at irequestservice lng ung naka-inject (wla appdbcontext)
public sealed class RequestsController : AuthenticatedControllerBase
{
    private readonly IRequestService _requests;

    public RequestsController(IRequestService requests)
    {
        _requests = requests;
    }

    // get: /requests - community feed ng open requests, pwedeng i-filter by category
    [HttpGet]
    public async Task<IActionResult> Index(RequestCategory? category, CancellationToken cancellationToken)
    {
        var items = await _requests.GetCommunityFeedAsync(CurrentUserId, category, cancellationToken);

        var vm = new RequestFeedVm
        {
            SelectedCategory = category,
            Requests = items
        };

        return View(vm);
    }

    // get: /requests/details/{id} - buong detalye ng request (nakatago ung exactaddress kung di pa confirmed)
    [HttpGet]
    public async Task<IActionResult> Details(Guid id, CancellationToken cancellationToken)
    {
        var detail = await _requests.GetRequestByIdAsync(id, CurrentUserId, cancellationToken);
        if (detail is null)
            return NotFound();

        var vm = new RequestDetailVm
        {
            Request = detail,
            IsRequester = detail.RequesterId == CurrentUserId,
            IsAssignedHelper = detail.HelperId.HasValue && detail.HelperId.Value == CurrentUserId
        };

        return View(vm);
    }

    // get: /requests/create - form pra sa bagong errand request
    [HttpGet]
    public IActionResult Create() => View(new CreateRequestVm());

    // post: /requests/create - validasyon muna (modelstate + e-201/e-202/e-203) bago i-save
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

    // get: /requests/edit/{id} - requester lng pwedeng magbukas ng edit form habang open pa ung status
    [HttpGet]
    public async Task<IActionResult> Edit(Guid id, CancellationToken cancellationToken)
    {
        var detail = await _requests.GetRequestByIdAsync(id, CurrentUserId, cancellationToken);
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

    // post: /requests/edit/{id} - update ng open request details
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

    // post: /requests/accept/{id} - helper mag-aaccept ng open task (may e-301, e-302, at xmin concurrency check)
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

    // post: /requests/confirmhelper/{id} - requester magcconfirm ng helper within 5 mins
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

    // post: /requests/declinehelper/{id} - requester magddecline ng helper, balik sa open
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

    // post: /requests/start/{id} - confirmed helper magsisimula na ng task (accepted -> inprogress)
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

    // post: /requests/markdelivered/{id} - helper magmamark na delivered na ung errand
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

    // post: /requests/confirmdelivery/{id} - requester magcconfirm na natanggap na ung delivery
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

    // post: /requests/cancel/{id} - requester o assigned helper pwedeng mag-cancel bago ma-deliver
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
