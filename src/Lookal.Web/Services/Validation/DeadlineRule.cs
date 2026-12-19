namespace Lookal.Web.Services.Validation;

// polymorphism - concrete implementation ng itaskvalidationrule pra sa e-201 (at least 30 mins ahead ung deadline)
public sealed class DeadlineRule : ITaskValidationRule
{
    public static readonly TimeSpan MinimumLeadTime = TimeSpan.FromMinutes(30);

    public TaskValidationError? Validate(CreateRequestDto request, DateTime utcNow)
    {
        // cinoconvert muna lahat sa utc pra tama ung comparison kahit anong timezone galing ung input
        var now = utcNow.Kind == DateTimeKind.Utc
            ? utcNow
            : DateTime.SpecifyKind(utcNow.ToUniversalTime(), DateTimeKind.Utc);

        var deadline = request.DeadlineUtc.Kind switch
        {
            DateTimeKind.Utc => request.DeadlineUtc,
            DateTimeKind.Local => request.DeadlineUtc.ToUniversalTime(),
            _ => DateTime.SpecifyKind(request.DeadlineUtc, DateTimeKind.Utc)
        };

        if (deadline < now.Add(MinimumLeadTime))
        {
            return new TaskValidationError(
                "E-201",
                nameof(CreateRequestDto.DeadlineUtc),
                TaskErrorMessages.E201);
        }

        return null;
    }
}
