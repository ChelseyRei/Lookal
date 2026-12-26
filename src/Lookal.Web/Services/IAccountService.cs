using Lookal.Web.Models;
using Lookal.Web.ViewModels;
using Microsoft.AspNetCore.Identity;

namespace Lookal.Web.Services;

// abstraction - interface pra sa registration, otp window validation, at account creation
public interface IAccountService
{
    Task<RegistrationStart> StartRegistrationAsync(RegisterViewModel model);

    Task<(ApplicationUser User, IdentityResult Result)> CreateAccountAsync(PendingRegistration pending);

    Task<PendingRegistration> RefreshOtpWindowAsync(PendingRegistration pending);

    bool IsPendingOtpExpired(PendingRegistration pending);

    Task<UserProfileDto?> GetProfileSummaryAsync(
        Guid userId,
        CancellationToken cancellationToken = default);
}
