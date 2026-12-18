using Lookal.Web.Models;

namespace Lookal.Web.Services.Validation;

// polymorphism - concrete implementation ng itaskvalidationrule pra sa e-202 (minimum fee ay 20 pesos)
public sealed class MinimumFeeRule : ITaskValidationRule
{
    public TaskValidationError? Validate(CreateRequestDto request, DateTime utcNow)
    {
        if (request.Fee < ErrandRequest.MinimumFeePhp)
        {
            return new TaskValidationError(
                "E-202",
                nameof(CreateRequestDto.Fee),
                TaskErrorMessages.E202);
        }

        return null;
    }
}
