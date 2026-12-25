namespace Lookal.Web.Services;

// inheritance - nagmamana sa backgroundservice ng asp.net core pra tumakbo periodically sa background
public sealed class TaskLifecycleBackgroundService : BackgroundService
{
    public static readonly TimeSpan DefaultSweepInterval = TimeSpan.FromMinutes(1);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<TaskLifecycleBackgroundService> _logger;
    private readonly TimeSpan _sweepInterval;

    public TaskLifecycleBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<TaskLifecycleBackgroundService> logger)
        : this(scopeFactory, logger, DefaultSweepInterval)
    {
    }

    internal TaskLifecycleBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<TaskLifecycleBackgroundService> logger,
        TimeSpan sweepInterval)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _sweepInterval = sweepInterval;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_sweepInterval);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // gumagawa ng bagong di scope kada tick kasi scoped ung dbcontext at processor
                using var scope = _scopeFactory.CreateScope();
                var processor = scope.ServiceProvider.GetRequiredService<ITaskLifecycleProcessor>();

                var result = await processor.RunSweepAsync(stoppingToken);

                if (result.ReleasedConfirmations > 0 ||
                    result.ExpiredRequests > 0 ||
                    result.AutoConfirmedDeliveries > 0 ||
                    result.AutoCompletedPaidTasks > 0)
                {
                    _logger.LogInformation(
                        "Task lifecycle sweep completed: released={Released}, expired={Expired}, autoConfirmed={AutoConfirmed}, autoCompleted={AutoCompleted}.",
                        result.ReleasedConfirmations,
                        result.ExpiredRequests,
                        result.AutoConfirmedDeliveries,
                        result.AutoCompletedPaidTasks);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // naka-catch pra di mag-crash ung buong web app kahit may transient db error sa background tick
                _logger.LogError(ex, "Error occurred during task lifecycle background sweep.");
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                    break;
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
