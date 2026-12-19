using Lookal.Web.Services.Moderation;
using Lookal.Web.Services.Validation;
using Microsoft.Extensions.DependencyInjection;

namespace Lookal.Web.Services;

// extension method pra isang linya lng ung idadagdag sa program.cs pag ready na mag-merge ung team
public static class TaskEngineServiceCollectionExtensions
{
    public static IServiceCollection AddLookalTaskEngine(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);

        // polymorphism - nireregister lahat ng itaskvalidationrule implementations pra mai-inject as ienumerable sa requestvalidator
        services.AddScoped<ITaskValidationRule, DeadlineRule>();
        services.AddScoped<ITaskValidationRule, MinimumFeeRule>();
        services.AddScoped<ITaskValidationRule, ProhibitedItemRule>();

        services.AddScoped<IRequestValidator, RequestValidator>();
        services.AddScoped<IRequestService, RequestService>();

        // priority 3 & 4 services - nakaregister na lahat dto pra 1 line pa din sa program.cs
        services.AddScoped<ICommunityService, CommunityService>();
        services.AddScoped<IChatService, ChatService>();
        services.AddScoped<ITransactionService, TransactionService>();
        services.AddScoped<IRatingService, RatingService>();

        // priority 5 services - safety, notifications, verification, polymorphic moderation, admin, at background worker
        services.AddScoped<ISafetyService, SafetyService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IFileStorageService, LocalPrivateFileStorageService>();
        services.AddScoped<IVerificationService, VerificationService>();

        // polymorphism - lahat ng imoderationactionhandler nakaregister pra ma-inject as ienumerable sa adminservice
        services.AddScoped<IModerationActionHandler, DismissModerationHandler>();
        services.AddScoped<IModerationActionHandler, WarnModerationHandler>();
        services.AddScoped<IModerationActionHandler, SuspendModerationHandler>();
        services.AddScoped<IModerationActionHandler, RemoveModerationHandler>();
        services.AddScoped<IAdminService, AdminService>();

        services.AddScoped<ITaskLifecycleProcessor, TaskLifecycleProcessor>();
        services.AddHostedService<TaskLifecycleBackgroundService>();

        return services;
    }
}
