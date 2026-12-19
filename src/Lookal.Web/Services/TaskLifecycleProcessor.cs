namespace Lookal.Web.Services;

// implementation ng itasklifecycleprocessor - pinapatakbo lahat ng 3 timeout rules sa isang sweep
public sealed class TaskLifecycleProcessor : ITaskLifecycleProcessor
{
    private readonly IRequestService _requestService;

    public TaskLifecycleProcessor(IRequestService requestService)
    {
        _requestService = requestService ?? throw new ArgumentNullException(nameof(requestService));
    }

    // pinapatakbo lahat ng timeout rules: 5-min confirm release, deadline expire, at 24-hr delivery auto-confirm
    public async Task<TaskSweepResult> RunSweepAsync(CancellationToken cancellationToken = default)
    {
        var released = await _requestService.ReleaseTimedOutConfirmationsAsync(cancellationToken);
        var expired = await _requestService.ExpireOverdueRequestsAsync(cancellationToken);
        var autoConfirmed = await _requestService.AutoConfirmDeliveriesAsync(cancellationToken);

        return new TaskSweepResult(released, expired, autoConfirmed);
    }
}
