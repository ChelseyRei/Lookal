using Lookal.Web.Services;
using Lookal.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace Lookal.Web.Controllers;

// abstraction - iverificationservice lng ung kausap dto pra sa id + selfie upload (e-401 validation nasa service)
public sealed class VerificationController : AuthenticatedControllerBase
{
    private readonly IVerificationService _verification;

    public VerificationController(IVerificationService verification)
    {
        _verification = verification;
    }

    [HttpGet]
    public IActionResult Index() => View(new SubmitVerificationVm());

    // kapag galing sa onboarding (step 4), babalik sa account/verifyid pag error pra di maligaw sa ibang layout
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Submit(
        SubmitVerificationVm model,
        bool fromOnboarding = false,
        CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid || model.IdPhoto is null || model.Selfie is null)
        {
            if (fromOnboarding)
            {
                TempData["Error"] = TaskErrorMessages.E401;
                return RedirectToAction("VerifyId", "Account");
            }

            return View("Index", model);
        }

        var idFile = await ReadUploadedFileAsync(model.IdPhoto, cancellationToken);
        var selfieFile = await ReadUploadedFileAsync(model.Selfie, cancellationToken);

        var result = await _verification.SubmitVerificationAsync(
            CurrentUserId,
            new SubmitVerificationDto(idFile, selfieFile),
            cancellationToken);

        if (!result.Succeeded)
        {
            if (fromOnboarding)
            {
                SetTempDataError(result.Errors);
                return RedirectToAction("VerifyId", "Account");
            }

            AddServiceErrorsToModelState(result.Errors);
            return View("Index", model);
        }

        TempData["Success"] = "Your ID and selfie have been submitted for admin review.";
        return RedirectToAction("Index", "Requests");
    }

    // helper pra i-convert ung iformfile sa uploadedfiledto (may cap sa stream pra di mag-allocate ng sobrang laki sa memory)
    private static async Task<UploadedFileDto> ReadUploadedFileAsync(
        IFormFile file,
        CancellationToken cancellationToken)
    {
        // pag sobra na sa 5 mb + 1 byte, wag na basahin lahat sa memory - sapat na un pra mahuli ng e-401 check
        var maxRead = VerificationService.MaxFileSizeBytes + 1;
        var lengthToRead = (int)Math.Min(file.Length, maxRead);

        await using var ms = new MemoryStream(lengthToRead);
        await using var stream = file.OpenReadStream();

        var buffer = new byte[81920];
        var totalRead = 0;

        while (totalRead < maxRead)
        {
            var toRead = Math.Min(buffer.Length, maxRead - totalRead);
            var read = await stream.ReadAsync(buffer.AsMemory(0, toRead), cancellationToken);
            if (read == 0)
                break;

            await ms.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            totalRead += read;
        }

        return new UploadedFileDto(file.FileName, ms.ToArray());
    }
}
