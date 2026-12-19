using Lookal.Web.Services;
using Lookal.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Lookal.Web.Controllers;

// abstraction - icommunityservice lng ung kausap ng controller, hiwalay ung user join at admin management actions
public sealed class CommunitiesController : AuthenticatedControllerBase
{
    private readonly ICommunityService _communities;

    public CommunitiesController(ICommunityService communities)
    {
        _communities = communities;
    }

    // get: /communities - listahan ng active communities + invite code join form
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var active = await _communities.GetActiveCommunitiesAsync(cancellationToken);
        return View(new CommunityListVm { Communities = active });
    }

    // post: /communities/join - sasali ung user sa community gamit ung invite code
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Join(JoinCommunityVm model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            var active = await _communities.GetActiveCommunitiesAsync(cancellationToken);
            return View("Index", new CommunityListVm { Communities = active, JoinForm = model });
        }

        var result = await _communities.JoinCommunityAsync(CurrentUserId, model.InviteCode, cancellationToken);
        if (!result.Succeeded)
        {
            SetTempDataError(result.Errors);
            return RedirectToAction(nameof(Index));
        }

        TempData["Success"] = $"You joined {result.Value!.Name}.";
        return RedirectToAction("Index", "Requests");
    }

    // get: /communities/create - admin-only form pra gumawa ng bagong community
    [HttpGet]
    [Authorize(Roles = "Admin")]
    public IActionResult Create() => View(new SaveCommunityVm());

    // post: /communities/create - admin-only create community
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Create(SaveCommunityVm model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return View(model);

        var dto = new CreateCommunityDto(
            model.Name,
            model.CenterLat,
            model.CenterLng,
            model.RadiusKm,
            model.InviteCode);

        var result = await _communities.CreateCommunityAsync(dto, cancellationToken);
        if (!result.Succeeded)
        {
            AddServiceErrorsToModelState(result.Errors);
            return View(model);
        }

        TempData["Success"] = $"Community \"{result.Value!.Name}\" created.";
        return RedirectToAction(nameof(Index));
    }

    // post: /communities/edit - admin-only update ng community details
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Edit(SaveCommunityVm model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid || model.Id is null)
            return View(model);

        var dto = new UpdateCommunityDto(
            model.Name,
            model.CenterLat,
            model.CenterLng,
            model.RadiusKm,
            model.InviteCode);

        var result = await _communities.UpdateCommunityAsync(model.Id.Value, dto, cancellationToken);
        if (!result.Succeeded)
        {
            AddServiceErrorsToModelState(result.Errors);
            return View(model);
        }

        TempData["Success"] = "Community updated.";
        return RedirectToAction(nameof(Index));
    }

    // post: /communities/toggleactive/{id} - admin-only activate o deactivate ng community
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> ToggleActive(Guid id, bool activate, CancellationToken cancellationToken)
    {
        var result = activate
            ? await _communities.ActivateCommunityAsync(id, cancellationToken)
            : await _communities.DeactivateCommunityAsync(id, cancellationToken);

        if (!result.Succeeded)
            SetTempDataError(result.Errors);
        else
            TempData["Success"] = activate ? "Community activated." : "Community deactivated.";

        return RedirectToAction(nameof(Index));
    }
}
