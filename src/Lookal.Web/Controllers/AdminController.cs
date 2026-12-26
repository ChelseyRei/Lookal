using Lookal.Web.Data;
using Lookal.Web.Services;
using Lookal.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Lookal.Web.Controllers;

// admin-only controller - naka [authorize(roles = admin)] lahat ng actions
[Authorize(Roles = DbInitializer.AdminRoleName)]
public sealed class AdminController : AuthenticatedControllerBase
{
    private readonly IAdminService _admin;
    private readonly IFileStorageService _storage;

    public AdminController(IAdminService admin, IFileStorageService storage)
    {
        _admin = admin;
        _storage = storage;
    }

    [HttpGet]
    public async Task<IActionResult> Verifications(CancellationToken cancellationToken)
    {
        var pending = await _admin.GetPendingVerificationsAsync(cancellationToken);
        return View(new AdminDashboardVm { PendingVerifications = pending });
    }

    // admin-only stream ng private id/selfie file (naka no-store header pra di ma-cache ng browser)
    [HttpGet]
    public async Task<IActionResult> VerificationFile(
        Guid submissionId,
        string kind,
        CancellationToken cancellationToken)
    {
        var isId = string.Equals(kind, "id", StringComparison.OrdinalIgnoreCase);
        var isSelfie = string.Equals(kind, "selfie", StringComparison.OrdinalIgnoreCase);
        if (!isId && !isSelfie)
            return BadRequest();

        var submission = await _admin.GetVerificationSubmissionByIdAsync(submissionId, cancellationToken);
        if (submission is null)
            return NotFound();

        var relativePath = isId ? submission.IdPhotoPath : submission.SelfiePath;
        var extension = Path.GetExtension(relativePath).ToLowerInvariant();
        var contentType = extension switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            _ => null
        };

        if (contentType is null)
            return NotFound();

        var bytes = await _storage.ReadPrivateFileAsync(relativePath, cancellationToken);
        if (bytes is null)
            return NotFound();

        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        Response.Headers.Pragma = "no-cache";
        Response.Headers["X-Content-Type-Options"] = "nosniff";

        return File(bytes, contentType);
    }

    [HttpGet]
    public Task<IActionResult> VerificationImage(
        Guid submissionId,
        string kind,
        CancellationToken cancellationToken) =>
        VerificationFile(submissionId, kind, cancellationToken);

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

    [HttpGet]
    public async Task<IActionResult> Reports(CancellationToken cancellationToken)
    {
        var openReports = await _admin.GetOpenReportsAsync(cancellationToken);
        return View(new AdminDashboardVm { OpenReports = openReports });
    }

    // dismiss, warn, suspend, o remove gamit polymorphic moderation handlers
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

    // direct admin removal ng kahit anong open/active request kahit wla pang report
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveRequest(
        Guid id,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _admin.RemoveRequestAsync(id, CurrentUserId, reason, cancellationToken);
        if (!result.Succeeded)
            SetTempDataError(result.Errors);
        else
            TempData["Success"] = "Request removed.";

        return RedirectToAction("Details", "Requests", new { id });
    }
}
