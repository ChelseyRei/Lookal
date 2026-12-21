namespace Lookal.Web.Services.Validation;

// polymorphism + ocp - iniikot lng ung lahat ng injected rules at runtime, wla mahabang if/else chain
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
