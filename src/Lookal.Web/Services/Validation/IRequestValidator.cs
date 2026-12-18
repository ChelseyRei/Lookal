namespace Lookal.Web.Services.Validation;

// abstraction - interface lng ung makikita ng service/controller, wla silang pake kung anong rules ung naka-plug sa loob
public interface IRequestValidator
{
    IReadOnlyList<TaskValidationError> Validate(CreateRequestDto request);
}
