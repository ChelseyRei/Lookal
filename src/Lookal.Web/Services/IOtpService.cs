namespace Lookal.Web.Services;

// abstraction + dip - interface lng ung gamit ng accountservice pra madaling palitan ung otp provider (dev stub vs firebase/sms)
public interface IOtpService
{
    Task SendCodeAsync(string phoneNumber);
    Task<bool> VerifyCodeAsync(string phoneNumber, string code);
}