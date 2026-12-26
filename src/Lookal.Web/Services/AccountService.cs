using System.Text.RegularExpressions;
using Lookal.Web.Models;
using Lookal.Web.ViewModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Lookal.Web.Services;

// Details a visitor has entered but not yet verified. Kept in TempData as JSON until the code is confirmed.
// The password is stored only as a hash.
public sealed record PendingRegistration(
    string FullName,
    DateOnly DateOfBirth,
    string PhoneNumber,
    string PasswordHash,
    DateTime? ExpiresAtUtc = null,
    int FailedAttempts = 0);

// Result of the checks before the OTP step. ErrorMessage is null when the details pass.
public sealed record RegistrationStart(
    PendingRegistration? Pending,
    string? ErrorField = null,
    string? ErrorMessage = null);

public sealed record UserProfileDto(
    string FullName,
    string PhoneNumber,
    VerificationStatus VerificationStatus);

public sealed class AccountService : IAccountService
{
    public static readonly TimeSpan OtpValidityWindow = TimeSpan.FromMinutes(10);
    public const int MaxOtpVerifyAttempts = 5;

    private static readonly TimeZoneInfo ManilaZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");
    private static readonly Regex PasswordPattern = new(
        @"^(?=.*[A-Za-z])(?=.*\d).+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IPasswordHasher<ApplicationUser> _passwordHasher;
    private readonly IOtpService _otp;
    private readonly TimeProvider _timeProvider;

    public AccountService(
        UserManager<ApplicationUser> userManager,
        IPasswordHasher<ApplicationUser> passwordHasher,
        IOtpService otp,
        TimeProvider? timeProvider = null)
    {
        _userManager = userManager ?? throw new ArgumentNullException(nameof(userManager));
        _passwordHasher = passwordHasher ?? throw new ArgumentNullException(nameof(passwordHasher));
        _otp = otp ?? throw new ArgumentNullException(nameof(otp));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    // Validates required fields, age (18+), password rules, mobile format and uniqueness, hashes the password, and sends an OTP.
    public async Task<RegistrationStart> StartRegistrationAsync(RegisterViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        if (string.IsNullOrWhiteSpace(model.FullName))
            return new RegistrationStart(null, nameof(RegisterViewModel.FullName), ErrorMessages.E101);

        if (model.DateOfBirth is null)
            return new RegistrationStart(null, nameof(RegisterViewModel.DateOfBirth), ErrorMessages.E101);

        if (string.IsNullOrWhiteSpace(model.PhoneNumber))
            return new RegistrationStart(null, nameof(RegisterViewModel.PhoneNumber), ErrorMessages.E101);

        if (string.IsNullOrWhiteSpace(model.Password))
            return new RegistrationStart(null, nameof(RegisterViewModel.Password), ErrorMessages.E101);

        // E-105: service-level 18+ check judged by Philippine time so callers outside MVC model binding cannot bypass it.
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var todayManila = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow, ManilaZone));
        if (model.DateOfBirth.Value.AddYears(18) > todayManila)
            return new RegistrationStart(null, nameof(RegisterViewModel.DateOfBirth), ErrorMessages.E105);

        if (model.Password.Length is < 8 or > 100)
        {
            return new RegistrationStart(
                null,
                nameof(RegisterViewModel.Password),
                "Your password must be at least 8 characters.");
        }

        if (!PasswordPattern.IsMatch(model.Password))
        {
            return new RegistrationStart(
                null,
                nameof(RegisterViewModel.Password),
                "Your password needs at least one letter and one number.");
        }

        // E-102: the number must be a valid Philippine mobile number.
        var phone = NormalizePhone(model.PhoneNumber);
        if (phone is null)
            return new RegistrationStart(null, nameof(RegisterViewModel.PhoneNumber), ErrorMessages.E102);

        // E-103: one account per mobile number. Checked before any code is sent.
        var alreadyRegistered = await _userManager.Users
            .AsNoTracking()
            .AnyAsync(u => u.PhoneNumber == phone);
        if (alreadyRegistered)
            return new RegistrationStart(null, nameof(RegisterViewModel.PhoneNumber), ErrorMessages.E103);

        // Hash the password now, so the plain text is never stored, even temporarily.
        var passwordHash = _passwordHasher.HashPassword(new ApplicationUser(), model.Password);

        var pending = new PendingRegistration(
            model.FullName.Trim(),
            model.DateOfBirth.Value,
            phone,
            passwordHash,
            ExpiresAtUtc: utcNow.Add(OtpValidityWindow),
            FailedAttempts: 0);

        await _otp.SendCodeAsync(phone);
        return new RegistrationStart(pending);
    }

    public async Task<PendingRegistration> RefreshOtpWindowAsync(PendingRegistration pending)
    {
        ArgumentNullException.ThrowIfNull(pending);

        await _otp.SendCodeAsync(pending.PhoneNumber);
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        return pending with
        {
            ExpiresAtUtc = utcNow.Add(OtpValidityWindow),
            FailedAttempts = 0
        };
    }

    public bool IsPendingOtpExpired(PendingRegistration pending)
    {
        ArgumentNullException.ThrowIfNull(pending);

        if (!pending.ExpiresAtUtc.HasValue)
            return false;

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        return utcNow > pending.ExpiresAtUtc.Value;
    }

    // Persists the new account after the OTP code has been confirmed.
    public async Task<(ApplicationUser User, IdentityResult Result)> CreateAccountAsync(PendingRegistration pending)
    {
        ArgumentNullException.ThrowIfNull(pending);

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = pending.PhoneNumber,
            PhoneNumber = pending.PhoneNumber,
            PhoneNumberConfirmed = true,   // confirmed by the OTP step
            FullName = pending.FullName,
            DateOfBirth = pending.DateOfBirth,
            PasswordHash = pending.PasswordHash,
            CreatedAt = _timeProvider.GetUtcNow().UtcDateTime
        };

        try
        {
            var result = await _userManager.CreateAsync(user);
            return (user, result);
        }
        catch (DbUpdateException)
        {
            // concurrent duplicate phone race sa unique index IX_AspNetUsers_PhoneNumber -> e-103
            var duplicate = IdentityResult.Failed(new IdentityError
            {
                Code = "DuplicatePhoneNumber",
                Description = ErrorMessages.E103
            });
            return (user, duplicate);
        }
    }

    // asnotracking read lang so accountcontroller doesn't touch appdbcontext directly
    public async Task<UserProfileDto?> GetProfileSummaryAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return await _userManager.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new UserProfileDto(
                u.FullName,
                u.PhoneNumber ?? u.UserName ?? string.Empty,
                u.VerificationStatus))
            .FirstOrDefaultAsync(cancellationToken);
    }

    // E-102 format rule. Accepts 09XX XXX XXXX or +639XX XXX XXXX, with spaces or dashes allowed.
    // Returns the stored form (+639XXXXXXXXX), or null if the input is not valid.
    public static string? NormalizePhone(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var text = raw.Trim();
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var allowed = IsAsciiDigit(c) || c == ' ' || c == '-' || (c == '+' && i == 0);
            if (!allowed)
                return null;
        }

        var digits = new string(text.Where(IsAsciiDigit).ToArray());

        if (digits.Length == 11 && digits.StartsWith("09", StringComparison.Ordinal))
            return "+63" + digits[1..];

        if (digits.Length == 12 && digits.StartsWith("639", StringComparison.Ordinal))
            return "+" + digits;

        return null;
    }

    private static bool IsAsciiDigit(char c) => c is >= '0' and <= '9';
}
