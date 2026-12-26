using System.ComponentModel.DataAnnotations;
using Lookal.Web.Models;
using Lookal.Web.Services;

namespace Lookal.Web.ViewModels;

// viewmodel pra sa community feed page (requests/index) - may category/sort filter, verification status, at listahan ng open requests
public sealed class RequestFeedVm
{
    public RequestCategory? SelectedCategory { get; set; }
    public string? SortBy { get; set; }
    public VerificationStatus CurrentVerificationStatus { get; set; }
    public bool ShowVerificationBanner { get; set; }
    public IReadOnlyList<RequestSummaryDto> Requests { get; set; } = Array.Empty<RequestSummaryDto>();
}

// viewmodel pra sa my requests at my tasks (active + history tabs) list pages
public sealed class RequestListVm
{
    public string Heading { get; set; } = string.Empty;
    public string ActiveTab { get; set; } = "active";
    public IReadOnlyList<RequestSummaryDto> Requests { get; set; } = Array.Empty<RequestSummaryDto>();
    public IReadOnlyList<RequestSummaryDto> HistoryRequests { get; set; } = Array.Empty<RequestSummaryDto>();
}

// viewmodel pra sa create request form (requests/create) - pwedeng i-bind directly ng frontend gamit asp-for
public sealed class CreateRequestVm
{
    [Required(ErrorMessage = "Title is required.")]
    [StringLength(150, ErrorMessage = "Title can be up to 150 characters.")]
    [Display(Name = "Task title")]
    public string Title { get; set; } = string.Empty;

    [Required(ErrorMessage = "Description is required.")]
    [StringLength(2000, ErrorMessage = "Description can be up to 2000 characters.")]
    [Display(Name = "Details")]
    public string Description { get; set; } = string.Empty;

    [Required]
    [Display(Name = "Category")]
    public RequestCategory Category { get; set; } = RequestCategory.Errands;

    [Range(-90, 90, ErrorMessage = "Latitude must be between -90 and 90.")]
    public double Lat { get; set; }

    [Range(-180, 180, ErrorMessage = "Longitude must be between -180 and 180.")]
    public double Lng { get; set; }

    [Required(ErrorMessage = "Deadline is required.")]
    [Display(Name = "Deadline (UTC)")]
    public DateTime DeadlineUtc { get; set; } = DateTime.UtcNow.AddHours(1);

    [Required(ErrorMessage = "Helper fee is required.")]
    [Range(20, 100000, ErrorMessage = TaskErrorMessages.E202)]
    [Display(Name = "Helper fee (₱)")]
    public decimal Fee { get; set; } = 20.00m;

    [Range(0, 100000, ErrorMessage = "Item budget cannot be negative.")]
    [Display(Name = "Estimated item budget (optional)")]
    public decimal? ItemBudget { get; set; }

    [StringLength(300, ErrorMessage = "Address can be up to 300 characters.")]
    [Display(Name = "Exact street address (shared only after confirming a helper)")]
    public string? ExactAddress { get; set; }
}

// viewmodel pra sa edit request form (requests/edit) - requester lng pwedeng mag-edit habang open pa
public sealed class EditRequestVm
{
    [Required]
    public Guid Id { get; set; }

    [Required(ErrorMessage = "Title is required.")]
    [StringLength(150, ErrorMessage = "Title can be up to 150 characters.")]
    [Display(Name = "Task title")]
    public string Title { get; set; } = string.Empty;

    [Required(ErrorMessage = "Description is required.")]
    [StringLength(2000, ErrorMessage = "Description can be up to 2000 characters.")]
    [Display(Name = "Details")]
    public string Description { get; set; } = string.Empty;

    [Required]
    [Display(Name = "Category")]
    public RequestCategory Category { get; set; }

    [Range(-90, 90, ErrorMessage = "Latitude must be between -90 and 90.")]
    public double Lat { get; set; }

    [Range(-180, 180, ErrorMessage = "Longitude must be between -180 and 180.")]
    public double Lng { get; set; }

    [Required(ErrorMessage = "Deadline is required.")]
    [Display(Name = "Deadline (UTC)")]
    public DateTime DeadlineUtc { get; set; }

    [Required(ErrorMessage = "Helper fee is required.")]
    [Range(20, 100000, ErrorMessage = TaskErrorMessages.E202)]
    [Display(Name = "Helper fee (₱)")]
    public decimal Fee { get; set; }

    [Range(0, 100000, ErrorMessage = "Item budget cannot be negative.")]
    [Display(Name = "Estimated item budget (optional)")]
    public decimal? ItemBudget { get; set; }

    [StringLength(300, ErrorMessage = "Address can be up to 300 characters.")]
    [Display(Name = "Exact street address")]
    public string? ExactAddress { get; set; }
}

// viewmodel pra sa request details page (requests/details) - may role flags pra alam ng frontend anong buttons ung ipapakita
public sealed class RequestDetailVm
{
    public RequestDetailDto Request { get; set; } = null!;
    public bool IsRequester { get; set; }
    public bool IsAssignedHelper { get; set; }
    public bool CanChat { get; set; }
    public bool CanConfirmPayment { get; set; }
    public bool CanSubmitRating { get; set; }
}
