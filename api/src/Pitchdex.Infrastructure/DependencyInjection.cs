using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pitchdex.Application.Common;
using Pitchdex.Application.Integrations;
using Pitchdex.Infrastructure.Calendly;
using Pitchdex.Infrastructure.Messaging;
using Pitchdex.Infrastructure.Messaging.Practice;
using Pitchdex.Infrastructure.Messaging.Unipile;
using Pitchdex.Infrastructure.Persistence;
using Pitchdex.Infrastructure.Security;

namespace Pitchdex.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        string connectionString,
        DevelopmentSeedOptions? sampleData,
        MessagingSettings messaging)
    {
        services.AddDbContext<AppDbContext>(options =>
        {
            options.UseNpgsql(connectionString).UseSnakeCaseNamingConvention();

            if (sampleData is not null)
            {
                options.UseAsyncSeeding((context, _, ct) => DevelopmentSeed.SeedAsync(context, sampleData, ct));
            }
        });

        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<PostgresBackgroundWork>();
        services.AddScoped<IWorkLocks>(sp => sp.GetRequiredService<PostgresBackgroundWork>());
        services.AddScoped<IEnrollmentClaims>(sp => sp.GetRequiredService<PostgresBackgroundWork>());

        AddMessaging(services, messaging);
        AddCalendly(services);

        return services;
    }

    /// <summary>Calendly needs no app key: each founder connects with their own token.</summary>
    private static void AddCalendly(IServiceCollection services)
    {
        services.AddDataProtection();
        services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
        services.AddHttpClient<ICalendlyClient, CalendlyClient>(http =>
        {
            http.BaseAddress = new Uri(CalendlyClient.BaseAddress);
            http.DefaultRequestHeaders.Add("Accept", "application/json");
            http.Timeout = TimeSpan.FromSeconds(30);
        });
    }

    /// <summary>Unipile when a key is set, otherwise the in-memory practice provider.</summary>
    private static void AddMessaging(IServiceCollection services, MessagingSettings messaging)
    {
        services.AddSingleton(messaging);

        // Always there, so the webhook endpoint can answer Not Found when webhooks are off.
        services.AddSingleton<UnipileWebhook>();

        if (messaging.UsesUnipile)
        {
            services.AddScoped(sp => new UnipileWebhookRegistration(sp.GetRequiredService<UnipileClient>()));
            services.AddHttpClient<UnipileClient>(http =>
            {
                http.BaseAddress = new Uri($"{messaging.UnipileApiUrl.TrimEnd('/')}/v2/");
                http.DefaultRequestHeaders.Add("X-API-KEY", messaging.UnipileApiKey);
                http.DefaultRequestHeaders.Add("Accept", "application/json");
                http.Timeout = TimeSpan.FromSeconds(30);
            });
            services.AddScoped<UnipileMessagingProvider>();
            Expose<UnipileMessagingProvider>(services, ServiceLifetime.Scoped);
        }
        else
        {
            // One shared instance, so pretend accounts and replies survive between requests.
            services.AddSingleton<PracticeMessagingProvider>();
            Expose<PracticeMessagingProvider>(services, ServiceLifetime.Singleton);
        }
    }

    /// <summary>Registers one provider class as every messaging interface.</summary>
    private static void Expose<TProvider>(IServiceCollection services, ServiceLifetime lifetime)
        where TProvider : class, IAccountProvider, IEmailChannel, ILinkedInChannel, IInboxProvider
    {
        services.Add(new ServiceDescriptor(typeof(IAccountProvider), sp => sp.GetRequiredService<TProvider>(), lifetime));
        services.Add(new ServiceDescriptor(typeof(IEmailChannel), sp => sp.GetRequiredService<TProvider>(), lifetime));
        services.Add(new ServiceDescriptor(typeof(ILinkedInChannel), sp => sp.GetRequiredService<TProvider>(), lifetime));
        services.Add(new ServiceDescriptor(typeof(IInboxProvider), sp => sp.GetRequiredService<TProvider>(), lifetime));
    }
}
