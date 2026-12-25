using System.ComponentModel.DataAnnotations;
using Lookal.Web.Services;

namespace Lookal.Web.ViewModels;

// viewmodel pra sa listahan ng active communities + join form (communities/index at account/joincommunity)
public sealed class CommunityListVm
{
    public IReadOnlyList<CommunitySummaryDto> Communities { get; set; } = Array.Empty<CommunitySummaryDto>();
    public JoinCommunityVm JoinForm { get; set; } = new();
    public Guid? CurrentCommunityId { get; set; }
    public string? CurrentCommunityName { get; set; }
    public bool FromOnboarding { get; set; }
}

// viewmodel pra sa pagsali ng user gamit ung invite code (communities/join)
public sealed class JoinCommunityVm
{
    [Required(ErrorMessage = "Invite code is required.")]
    [StringLength(32, ErrorMessage = "Invite code can be up to 32 characters.")]
    [Display(Name = "Community invite code")]
    public string InviteCode { get; set; } = string.Empty;
}

// viewmodel pra sa admin create/edit ng community (communities/create at communities/edit)
public sealed class SaveCommunityVm
{
    public Guid? Id { get; set; }

    [Required(ErrorMessage = "Community name is required.")]
    [StringLength(120, ErrorMessage = "Name can be up to 120 characters.")]
    [Display(Name = "Community name")]
    public string Name { get; set; } = string.Empty;

    [Range(-90, 90, ErrorMessage = "Latitude must be between -90 and 90.")]
    [Display(Name = "Center latitude")]
    public double CenterLat { get; set; }

    [Range(-180, 180, ErrorMessage = "Longitude must be between -180 and 180.")]
    [Display(Name = "Center longitude")]
    public double CenterLng { get; set; }

    [Range(0.1, 100, ErrorMessage = "Radius must be greater than zero.")]
    [Display(Name = "Radius (km)")]
    public double RadiusKm { get; set; } = 2.0;

    [Required(ErrorMessage = "Invite code is required.")]
    [StringLength(32, ErrorMessage = "Invite code can be up to 32 characters.")]
    [Display(Name = "Invite code")]
    public string InviteCode { get; set; } = string.Empty;
}
