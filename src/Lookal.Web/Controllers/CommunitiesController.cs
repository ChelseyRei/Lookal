using Lookal.Web.Data;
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

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var isAdmin = User.IsInRole(DbInitializer.AdminRoleName);
        var items = isAdmin
            ? await _communities.GetAllCommunitiesForAdminAsync(cancellationToken)
            : await _communities.GetActiveCommunitiesAsync(cancellationToken);

        var current = isAdmin
            ? null
            : await _communities.GetUserCurrentCommunityAsync(CurrentUserId, cancellationToken);

        return View(new CommunityListVm
        {
            Communities = items,
            CurrentCommunityId = current?.Id,
            CurrentCommunityName = current?.Name,
            FromOnboarding = false
        });
    }

    // kapag galing sa onboarding (step 3), tutuloy sa verifyid pag success at babalik sa step 3 pag error
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Join(
        JoinCommunityVm model,
        bool fromOnboarding = false,
        CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid)
        {
            if (fromOnboarding)
            {
                TempData["Error"] = "Please enter a valid community invite code.";
                return RedirectToAction("JoinCommunity", "Account");
            }

            var isAdmin = User.IsInRole(DbInitializer.AdminRoleName);
            var items = isAdmin
                ? await _communities.GetAllCommunitiesForAdminAsync(cancellationToken)
                : await _communities.GetActiveCommunitiesAsync(cancellationToken);

            var current = isAdmin
                ? null
                : await _communities.GetUserCurrentCommunityAsync(CurrentUserId, cancellationToken);

            return View("Index", new CommunityListVm
            {
                Communities = items,
                JoinForm = model,
                CurrentCommunityId = current?.Id,
                CurrentCommunityName = current?.Name,
                FromOnboarding = false
            });
        }

        var result = await _communities.JoinCommunityAsync(CurrentUserId, model.InviteCode, cancellationToken);
        if (!result.Succeeded)
        {
            SetTempDataError(result.Errors);
            return fromOnboarding
                ? RedirectToAction("JoinCommunity", "Account")
                : RedirectToAction(nameof(Index));
        }

        TempData["Success"] = $"You joined {result.Value!.Name}.";
        return fromOnboarding
            ? RedirectToAction("VerifyId", "Account")
            : RedirectToAction("Index", "Requests");
    }

    // pipili ung user ng community mula sa listahan (onboarding -> verifyid, normal -> requests/index)
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Choose(
        Guid communityId,
        bool fromOnboarding = false,
        CancellationToken cancellationToken = default)
    {
        if (User.IsInRole(DbInitializer.AdminRoleName))
        {
            TempData["Error"] = "Admins manage communities instead of joining one.";
            return RedirectToAction(nameof(Index));
        }

        var result = await _communities.JoinCommunityByIdAsync(CurrentUserId, communityId, cancellationToken);
        if (!result.Succeeded)
        {
            SetTempDataError(result.Errors);
            return fromOnboarding
                ? RedirectToAction("JoinCommunity", "Account")
                : RedirectToAction(nameof(Index));
        }

        TempData["Success"] = $"You joined {result.Value!.Name}.";
        return fromOnboarding
            ? RedirectToAction("VerifyId", "Account")
            : RedirectToAction("Index", "Requests");
    }

    [HttpGet]
    [Authorize(Roles = DbInitializer.AdminRoleName)]
    public IActionResult Create() => View(new SaveCommunityVm());

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = DbInitializer.AdminRoleName)]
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

    [HttpGet]
    [Authorize(Roles = DbInitializer.AdminRoleName)]
    public async Task<IActionResult> Edit(Guid id, CancellationToken cancellationToken)
    {
        var community = await _communities.GetByIdAsync(id, cancellationToken);
        if (community is null)
            return NotFound();

        return View(new SaveCommunityVm
        {
            Id = community.Id,
            Name = community.Name,
            CenterLat = community.CenterLat,
            CenterLng = community.CenterLng,
            RadiusKm = community.RadiusKm,
            InviteCode = community.InviteCode
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = DbInitializer.AdminRoleName)]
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

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = DbInitializer.AdminRoleName)]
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
