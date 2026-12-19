using System.ComponentModel.DataAnnotations;
using Lookal.Web.Models;
using Lookal.Web.Services;

namespace Lookal.Web.ViewModels;

// viewmodel pra sa submit report form (safety/report)
public sealed class SubmitReportVm
{
    [Required]
    [Display(Name = "Target type")]
    public ReportTargetType TargetType { get; set; }

    [Required]
    public Guid TargetId { get; set; }

    [Required(ErrorMessage = "Please provide a reason.")]
    [StringLength(200, ErrorMessage = "Reason can be up to 200 characters.")]
    [Display(Name = "Reason")]
    public string Reason { get; set; } = string.Empty;

    [StringLength(2000, ErrorMessage = "Note can be up to 2000 characters.")]
    [Display(Name = "Additional details (optional)")]
    public string? Note { get; set; }
}

// viewmodel pra sa blocked users management page (safety/blocked)
public sealed class BlockedUsersVm
{
    public IReadOnlyList<BlockedUserDto> BlockedUsers { get; set; } = Array.Empty<BlockedUserDto>();
}
