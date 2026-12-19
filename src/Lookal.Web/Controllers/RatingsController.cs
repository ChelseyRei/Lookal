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

    // post: /ratings/submit - magsusubmit ng 1-5 stars rating within 7 days after completion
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

    // get: /ratings/reputation/{userId?} - reputation summary ng sarili o ng ibang user (average rating, tasks, tier)
    [HttpGet]
    public async Task<IActionResult> Reputation(Guid? userId, CancellationToken cancellationToken)
    {
        var targetId = userId ?? CurrentUserId;
        var summary = await _ratings.GetUserReputationAsync(targetId, cancellationToken);
        return View(new UserReputationVm { Reputation = summary });
    }
}
