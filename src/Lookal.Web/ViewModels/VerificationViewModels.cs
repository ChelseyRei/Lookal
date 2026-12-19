using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;

namespace Lookal.Web.ViewModels;

// viewmodel pra sa helper id + selfie upload form (verification/submit) - naka iformfile pra direct file upload sa frontend
public sealed class SubmitVerificationVm
{
    [Required(ErrorMessage = "Government ID photo is required.")]
    [Display(Name = "Government ID (JPG or PNG, max 5 MB)")]
    public IFormFile? IdPhoto { get; set; }

    [Required(ErrorMessage = "Selfie photo is required.")]
    [Display(Name = "Selfie (JPG or PNG, max 5 MB)")]
    public IFormFile? Selfie { get; set; }
}
