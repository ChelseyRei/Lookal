namespace Lookal.Web.Services.Validation;

// abstraction + polymorphism - kontrata pra sa bawat validation rule ng task
// kahit magdagdag ng bagong rule class sa future, di na kailangan baguhin ung ibang code
public interface ITaskValidationRule
{
    TaskValidationError? Validate(CreateRequestDto request, DateTime utcNow);
}
