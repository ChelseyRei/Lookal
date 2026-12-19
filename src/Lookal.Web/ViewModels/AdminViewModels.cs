using System.ComponentModel.DataAnnotations;
using Lookal.Web.Models;
using Lookal.Web.Services;

namespace Lookal.Web.ViewModels;

// viewmodel pra sa admin overview queues (pending id verifications at open reports)
public sealed class AdminDashboardVm
{
    public IReadOnlyList<VerificationSubmissionDto> PendingVerifications { get; set; } = Array.Empty<VerificationSubmissionDto>();
    public IReadOnlyList<ReportDto> OpenReports { get; set; } = Array.Empty<ReportDto>();
}

// viewmodel pra sa admin report moderation form (admin/moderatereport)
public sealed class ModerateReportVm
{
    [Required]
    public Guid ReportId { get; set; }

    [Required]
    [Display(Name = "Moderation action")]
    public ReportStatus Action { get; set; }

    [StringLength(1000, ErrorMessage = "Admin note can be up to 1000 characters.")]
    [Display(Name = "Admin note (optional)")]
    public string? AdminNote { get; set; }
}

// viewmodel pra sa admin id verification review / rejection reason (admin/rejectverification)
public sealed class ReviewVerificationVm
{
    [Required]
    public Guid SubmissionId { get; set; }

    [Required(ErrorMessage = "Please provide a rejection reason.")]
    [StringLength(500, ErrorMessage = "Reason can be up to 500 characters.")]
    [Display(Name = "Rejection reason")]
    public string Reason { get; set; } = string.Empty;
}
