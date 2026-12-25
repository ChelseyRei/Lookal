using Lookal.Web.Models;
using Lookal.Web.Services;

namespace Lookal.Web.ViewModels;

public sealed class ProfileVm
{
    public string FullName { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public VerificationStatus VerificationStatus { get; set; }
    public string? CommunityName { get; set; }
    public UserReputationDto? Reputation { get; set; }
}
