using Lookal.Web.Services;
using Lookal.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace Lookal.Web.Controllers;

// abstraction - isafetyservice lng ung kausap dto pra sa user/request reporting at block management
public sealed class SafetyController : AuthenticatedControllerBase
{
    private readonly ISafetyService _safety;

    public SafetyController(ISafetyService safety)
    {
        _safety = safety;
    }

    // post: /safety/report - magsusubmit ng safety report sa isang user o request
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Report(SubmitReportVm model, string? returnUrl, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Please provide a valid reason for your report.";
            return LocalRedirectOrHome(returnUrl);
        }

        var result = await _safety.SubmitReportAsync(
            CurrentUserId,
            new SubmitReportDto(model.TargetType, model.TargetId, model.Reason, model.Note),
            cancellationToken);

        if (!result.Succeeded)
            SetTempDataError(result.Errors);
        else
            TempData["Success"] = "Report submitted. Our admins will review it.";

        return LocalRedirectOrHome(returnUrl);
    }

    // post: /safety/block/{blockedUserId} - ibblock ung isang user pra di na makita sa feed/matching
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Block(Guid blockedUserId, CancellationToken cancellationToken)
    {
        var result = await _safety.BlockUserAsync(CurrentUserId, blockedUserId, cancellationToken);
        if (!result.Succeeded)
            SetTempDataError(result.Errors);
        else
            TempData["Success"] = "User blocked.";

        return RedirectToAction(nameof(Blocked));
    }

    // post: /safety/unblock/{blockedUserId} - ia-unblock ung user (idempotent)
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Unblock(Guid blockedUserId, CancellationToken cancellationToken)
    {
        var result = await _safety.UnblockUserAsync(CurrentUserId, blockedUserId, cancellationToken);
        if (!result.Succeeded)
            SetTempDataError(result.Errors);
        else
            TempData["Success"] = "User unblocked.";

        return RedirectToAction(nameof(Blocked));
    }

    // get: /safety/blocked - listahan ng mga naka-block na account ng logged-in user
    [HttpGet]
    public async Task<IActionResult> Blocked(CancellationToken cancellationToken)
    {
        var blocked = await _safety.GetBlockedUsersAsync(CurrentUserId, cancellationToken);
        return View(new BlockedUsersVm { BlockedUsers = blocked });
    }

    private IActionResult LocalRedirectOrHome(string? returnUrl)
    {
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            return LocalRedirect(returnUrl);

        return RedirectToAction("Index", "Requests");
    }
}
