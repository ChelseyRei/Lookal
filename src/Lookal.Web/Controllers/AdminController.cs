using Lookal.Web.Services;
using Lookal.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Lookal.Web.Controllers;

// admin-only controller - naka [authorize(roles = "admin")] lahat ng actions at iadminservice lng ung dependency
[Authorize(Roles = "Admin")]
public sealed class AdminController : AuthenticatedControllerBase
{
    private readonly IAdminService _admin;

    public AdminController(IAdminService admin)
    {
        _admin = admin;
    }

    // get: /admin/verifications - queue ng pending helper id verification submissions
    [HttpGet]
    public async Task<IActionResult> Verifications(CancellationToken cancellationToken)
    {
        var pending = await _admin.GetPendingVerificationsAsync(cancellationToken);
        return View(new AdminDashboardVm { PendingVerifications = pending });
    }

    // post: /admin/approveverification/{submissionId} - approve id ng helper
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApproveVerification(Guid submissionId, CancellationToken cancellationToken)
    {
        var result = await _admin.ApproveVerificationAsync(submissionId, CurrentUserId, cancellationToken);
        if (!result.Succeeded)
            SetTempDataError(result.Errors);
        else
            TempData["Success"] = "Verification approved.";

        return RedirectToAction(nameof(Verifications));
    }

    // post: /admin/rejectverification - reject id ng helper na may reason
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RejectVerification(ReviewVerificationVm model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Please provide a rejection reason.";
            return RedirectToAction(nameof(Verifications));
        }

        var result = await _admin.RejectVerificationAsync(
            model.SubmissionId,
            CurrentUserId,
            model.Reason,
            cancellationToken);

        if (!result.Succeeded)
            SetTempDataError(result.Errors);
        else
            TempData["Success"] = "Verification rejected.";

        return RedirectToAction(nameof(Verifications));
    }

    // get: /admin/reports - queue ng open safety/abuse reports
    [HttpGet]
    public async Task<IActionResult> Reports(CancellationToken cancellationToken)
    {
        var openReports = await _admin.GetOpenReportsAsync(cancellationToken);
        return View(new AdminDashboardVm { OpenReports = openReports });
    }

    // post: /admin/moderatereport - dismiss, warn, suspend, o remove gamit polymorphic moderation handlers
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ModerateReport(ModerateReportVm model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Please select a valid moderation action.";
            return RedirectToAction(nameof(Reports));
        }

        var result = await _admin.ModerateReportAsync(
            model.ReportId,
            CurrentUserId,
            model.Action,
            model.AdminNote,
            cancellationToken);

        if (!result.Succeeded)
            SetTempDataError(result.Errors);
        else
            TempData["Success"] = $"Report resolved with action: {model.Action}.";

        return RedirectToAction(nameof(Reports));
    }
}
