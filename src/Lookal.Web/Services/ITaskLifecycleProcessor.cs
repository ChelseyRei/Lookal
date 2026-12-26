namespace Lookal.Web.Services;

// result summary ng isang sweep ng background worker (ilan ung na-release, na-expire, na-auto-confirm, at na-auto-complete)
public sealed record TaskSweepResult(
    int ReleasedConfirmations,
    int ExpiredRequests,
    int AutoConfirmedDeliveries,
    int AutoCompletedPaidTasks = 0);

// abstraction - nakahiwalay ung sweep logic sa backgroundservice pra madaling ma-unit test nang di nag-aantay ng timer
public interface ITaskLifecycleProcessor
{
    Task<TaskSweepResult> RunSweepAsync(CancellationToken cancellationToken = default);
}
