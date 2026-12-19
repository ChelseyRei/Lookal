namespace Lookal.Web.Services.Validation;

// polymorphism - iniikot lng ung lahat ng validation rules dto, kahit magdagdag ng bago di na need baguhin to
public sealed class RequestValidator : IRequestValidator
{
    private readonly IEnumerable<ITaskValidationRule> _rules;
    private readonly TimeProvider _timeProvider;

    public RequestValidator(IEnumerable<ITaskValidationRule> rules, TimeProvider? timeProvider = null)
    {
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public IReadOnlyList<TaskValidationError> Validate(CreateRequestDto request)
    {
        ArgumentNullException.ThrowIfNull(request);

        // gumagamit ng timeprovider pra utc ung oras at madaling ma-mock sa unit tests
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var errors = new List<TaskValidationError>();

        foreach (var rule in _rules)
        {
            var error = rule.Validate(request, utcNow);
            if (error is not null)
                errors.Add(error);
        }

        return errors;
    }
}
