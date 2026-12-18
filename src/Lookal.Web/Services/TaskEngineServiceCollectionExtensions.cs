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

        return services;
    }
}
