namespace Lookal.Web.Services.Validation;

// abstraction + polymorphism + ocp - kontrata pra sa bawat task validation rule
// open/closed: pwedeng magdagdag ng bagong rule class nang di binabago ung requestvalidator
public interface ITaskValidationRule
{
    TaskValidationError? Validate(CreateRequestDto request, DateTime utcNow);
}
