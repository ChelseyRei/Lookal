namespace Lookal.Web.Services;

// implementation ng itasklifecycleprocessor - pinapatakbo lahat ng 3 timeout rules sa isang sweep
public sealed class TaskLifecycleProcessor : ITaskLifecycleProcessor
{
    private readonly IRequestService _requestService;

    public TaskLifecycleProcessor(IRequestService requestService)
    {
        _requestService = requestService ?? throw new ArgumentNullException(nameof(requestService));
    }

    // 1) 5-min pending confirmation timeout -> open
    // 2) past deadline open requests -> expired
    // 3) 24-hr delivered requests -> auto-confirmed (awaitingpayment)
    public async Task<TaskSweepResult> RunSweepAsync(CancellationToken cancellationToken = default)
    {
        var released = await _requestService.ReleaseTimedOutConfirmationsAsync(cancellationToken);
        var expired = await _requestService.ExpireOverdueRequestsAsync(cancellationToken);
        var autoConfirmed = await _requestService.AutoConfirmDeliveriesAsync(cancellationToken);

        return new TaskSweepResult(released, expired, autoConfirmed);
    }
}
