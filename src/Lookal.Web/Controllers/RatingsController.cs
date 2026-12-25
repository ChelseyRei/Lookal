using Lookal.Web.Data;
using Lookal.Web.Services;
using Lookal.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace Lookal.Web.Controllers;

// abstraction - iratingservice lng ung kausap dto pra sa mutual ratings at user reputation summary
public sealed class RatingsController : AuthenticatedControllerBase
{
    private readonly IRatingService _ratings;

    public RatingsController(IRatingService ratings)
    {
        _ratings = ratings;
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Submit(SubmitRatingVm model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Please choose a rating between 1 and 5 stars.";
            return RedirectToAction("Details", "Requests", new { id = model.RequestId });
        }

        var result = await _ratings.SubmitRatingAsync(
            CurrentUserId,
            new SubmitRatingDto(model.RequestId, model.Stars, model.Comment),
            cancellationToken);

        if (!result.Succeeded)
            SetTempDataError(result.Errors);
        else
            TempData["Success"] = "Thank you for submitting your rating.";

        return RedirectToAction("Details", "Requests", new { id = model.RequestId });
    }

    [HttpGet]
    public async Task<IActionResult> Reputation(Guid? userId, CancellationToken cancellationToken)
    {
        var targetId = userId ?? CurrentUserId;
        var isAdmin = User.IsInRole(DbInitializer.AdminRoleName);

        var result = await _ratings.GetVisibleUserReputationAsync(
            targetId,
            CurrentUserId,
            isAdmin,
            cancellationToken);

        if (!result.Succeeded || result.Value is null)
            return NotFound();

        return View(new UserReputationVm { Reputation = result.Value });
    }
}
