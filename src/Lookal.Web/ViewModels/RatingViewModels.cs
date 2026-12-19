using System.ComponentModel.DataAnnotations;
using Lookal.Web.Services;

namespace Lookal.Web.ViewModels;

// viewmodel pra sa mutual rating form (ratings/submit) - 1 to 5 stars + optional comment max 300 chars
public sealed class SubmitRatingVm
{
    [Required]
    public Guid RequestId { get; set; }

    [Required]
    [Range(1, 5, ErrorMessage = "Rating must be between 1 and 5 stars.")]
    [Display(Name = "Rating (1–5 stars)")]
    public int Stars { get; set; } = 5;

    [StringLength(300, ErrorMessage = "Comment can be up to 300 characters.")]
    [Display(Name = "Comment (optional)")]
    public string? Comment { get; set; }
}

// viewmodel pra sa user reputation card/page (ratings/reputation)
public sealed class UserReputationVm
{
    public UserReputationDto Reputation { get; set; } = null!;
}
