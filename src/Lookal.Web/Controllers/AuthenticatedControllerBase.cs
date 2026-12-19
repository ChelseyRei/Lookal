using System.Security.Claims;
using Lookal.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Lookal.Web.Controllers;

// inheritance - abstract base controller pra sa lahat ng authenticated controllers natin
// nakalagay dto ung [authorize], currentuserid helper, at error-mapping helpers pra di paulit-ulit
[Authorize]
public abstract class AuthenticatedControllerBase : Controller
{
    // kinukuha ung logged-in user guid mula sa claimtypes.nameidentifier
    protected Guid CurrentUserId
    {
        get
        {
            var raw = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (Guid.TryParse(raw, out var id))
                return id;

            throw new InvalidOperationException("Authenticated user does not have a valid NameIdentifier GUID claim.");
        }
    }

    // ginagamit pag form post na babalik sa view - nilalagay ung service errors sa modelstate pra makita sa asp-validation-for
    protected void AddServiceErrorsToModelState(IReadOnlyList<TaskValidationError> errors)
    {
        foreach (var error in errors)
            ModelState.AddModelError(error.Field, error.Message);
    }

    // ginagamit pag redirect post - nilalagay ung unang error message sa tempdata["error"] pra ipakita ng frontend alert
    protected void SetTempDataError(IReadOnlyList<TaskValidationError> errors, string fallback = "Action could not be completed.")
    {
        TempData["Error"] = errors.Count > 0 ? errors[0].Message : fallback;
    }
}
