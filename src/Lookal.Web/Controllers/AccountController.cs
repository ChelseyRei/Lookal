using System.Security.Claims;
using System.Text.Json;
using Lookal.Web.Data;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Lookal.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Lookal.Web.Controllers;

public class AccountController : Controller
{
    private const string PendingKey = "PendingRegistration";

    private readonly IAccountService _accounts;
    private readonly IOtpService _otp;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly ICommunityService _communities;
    private readonly IRatingService _ratings;

    public AccountController(
        IAccountService accounts,
        IOtpService otp,
        SignInManager<ApplicationUser> signInManager,
        ICommunityService communities,
        IRatingService ratings)
    {
        _accounts = accounts;
        _otp = otp;
        _signInManager = signInManager;
        _communities = communities;
        _ratings = ratings;
    }

    [HttpGet]
    public IActionResult Register() => View(new RegisterViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model)
    {
        if (!ModelState.IsValid)
            return RedisplayRegister(model);

        var start = await _accounts.StartRegistrationAsync(model);
        if (start.ErrorMessage is not null)
        {
            ModelState.AddModelError(start.ErrorField ?? string.Empty, start.ErrorMessage);
            return RedisplayRegister(model);
        }

        // Nothing is saved to the database yet. The pending details wait in TempData for the code.
        TempData[PendingKey] = JsonSerializer.Serialize(start.Pending);
        return RedirectToAction(nameof(VerifyOtp));
    }

    [HttpGet]
    public IActionResult VerifyOtp()
    {
        if (PeekPending() is null)
            return RedirectToAction(nameof(Register));

        return View(new VerifyOtpViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> VerifyOtp(VerifyOtpViewModel model)
    {
        var pending = PeekPending();
        if (pending is null)
            return RedirectToAction(nameof(Register));

        if (!ModelState.IsValid)
            return View(model);

        // E-104: expired OTP window. Keep pending details so the user can tap Resend code.
        if (_accounts.IsPendingOtpExpired(pending))
        {
            ModelState.AddModelError(nameof(VerifyOtpViewModel.Code), ErrorMessages.E104);
            return View(model);
        }

        // E-104: wrong code, capped at MaxOtpVerifyAttempts to prevent brute-forcing.
        if (!await _otp.VerifyCodeAsync(pending.PhoneNumber, model.Code))
        {
            var updated = pending with { FailedAttempts = pending.FailedAttempts + 1 };
            if (updated.FailedAttempts >= AccountService.MaxOtpVerifyAttempts)
            {
                TempData.Remove(PendingKey);
                TempData["Error"] = ErrorMessages.E104;
                return RedirectToAction(nameof(Register));
            }

            TempData[PendingKey] = JsonSerializer.Serialize(updated);
            ModelState.AddModelError(nameof(VerifyOtpViewModel.Code), ErrorMessages.E104);
            return View(model);
        }

        var (user, result) = await _accounts.CreateAccountAsync(pending);
        if (!result.Succeeded)
        {
            // Another request can take the same number between the check and this save.
            var isDuplicate = result.Errors.Any(e => e.Code is "DuplicateUserName" or "DuplicatePhoneNumber");
            ModelState.AddModelError(string.Empty,
                isDuplicate ? ErrorMessages.E103 : "We couldn't create your account. Try again.");
            return View(model);
        }

        TempData.Remove(PendingKey);
        await _signInManager.SignInAsync(user, isPersistent: false);
        return RedirectToAction(nameof(JoinCommunity));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResendCode()
    {
        var pending = PeekPending();
        if (pending is null)
            return RedirectToAction(nameof(Register));

        var refreshed = await _accounts.RefreshOtpWindowAsync(pending);
        TempData[PendingKey] = JsonSerializer.Serialize(refreshed);
        TempData["Status"] = "We sent you a new code.";
        return RedirectToAction(nameof(VerifyOtp));
    }

    [HttpGet]
    public IActionResult Login() => View(new LoginViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid)
            return RedisplayLogin(model);

        var phone = AccountService.NormalizePhone(model.PhoneNumber);
        if (phone is null)
        {
            ModelState.AddModelError(string.Empty, ErrorMessages.LoginFailed);
            return RedisplayLogin(model);
        }

        var user = await _signInManager.UserManager.FindByNameAsync(phone);
        if (user is null)
        {
            ModelState.AddModelError(string.Empty, ErrorMessages.LoginFailed);
            return RedisplayLogin(model);
        }

        var check = await _signInManager.CheckPasswordSignInAsync(
            user, model.Password, lockoutOnFailure: true);

        if (check.Succeeded)
        {
            if (user.Status == AccountStatus.Suspended)
            {
                ModelState.AddModelError(string.Empty, TaskErrorMessages.E501);
                return RedisplayLogin(model);
            }

            await _signInManager.SignInAsync(user, isPersistent: false);
            return RedirectToAction("Index", "Requests");
        }

        ModelState.AddModelError(string.Empty, check.IsLockedOut
            ? "Too many failed attempts. Wait a few minutes and try again."
            : ErrorMessages.LoginFailed);

        return RedisplayLogin(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await _signInManager.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Suspended() => View();

    // redirect non-admins away from default identity /Account/AccessDenied 404
    [HttpGet]
    [AllowAnonymous]
    public IActionResult AccessDenied()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            TempData["Error"] = "You do not have permission to access that page.";
            return RedirectToAction("Index", "Requests");
        }

        return RedirectToAction(nameof(Login));
    }

    [Authorize]
    [HttpGet]
    public async Task<IActionResult> JoinCommunity(CancellationToken cancellationToken)
    {
        var activeCommunities = await _communities.GetActiveCommunitiesAsync(cancellationToken);

        CommunitySummaryDto? current = null;
        if (!User.IsInRole(DbInitializer.AdminRoleName) && TryGetCurrentUserId(out var userId))
        {
            current = await _communities.GetUserCurrentCommunityAsync(userId, cancellationToken);
        }

        return View(new CommunityListVm
        {
            Communities = activeCommunities,
            CurrentCommunityId = current?.Id,
            CurrentCommunityName = current?.Name,
            FromOnboarding = true
        });
    }
    
    [Authorize]
    public IActionResult VerifyId() => View();

    [Authorize]
    [HttpGet]
    public async Task<IActionResult> Profile(CancellationToken cancellationToken)
    {
        ViewData["NavActive"] = "profile";

        // fallback to login if user record is missing na
        if (!TryGetCurrentUserId(out var userId))
            return RedirectToAction(nameof(Login));

        var profile = await _accounts.GetProfileSummaryAsync(userId, cancellationToken);
        if (profile is null)
            return RedirectToAction(nameof(Login));

        var currentCommunity = await _communities.GetUserCurrentCommunityAsync(userId, cancellationToken);
        var reputation = await _ratings.GetUserReputationAsync(userId, cancellationToken);

        return View(new ProfileVm
        {
            FullName = profile.FullName,
            PhoneNumber = profile.PhoneNumber,
            VerificationStatus = profile.VerificationStatus,
            CommunityName = currentCommunity?.Name,
            Reputation = reputation
        });
    }

    private bool TryGetCurrentUserId(out Guid userId) =>
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);

    // Reads the pending registration without removing it, so it survives the next request.
    private PendingRegistration? PeekPending()
    {
        TempData.Keep(PendingKey);
        return TempData.Peek(PendingKey) is string json
            ? JsonSerializer.Deserialize<PendingRegistration>(json)
            : null;
    }

    // Clear the password before redisplaying a form, so it isn't echoed back into the page.
    private IActionResult RedisplayRegister(RegisterViewModel model)
    {
        model.Password = string.Empty;
        return View("Register", model);
    }

    private IActionResult RedisplayLogin(LoginViewModel model)
    {
        model.Password = string.Empty;
        return View("Login", model);
    }
}
