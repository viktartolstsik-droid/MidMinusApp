using Microsoft.Extensions.Options;

namespace Processor;

public static class ReadingNotifierRegistration
{
    public static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(2);

    public static IServiceCollection AddReadingNotifier(this IServiceCollection services)
    {
        services.AddHttpClient<IReadingNotifier, ReadingNotifier>((provider, http) =>
        {
            var notification = provider.GetRequiredService<IOptions<NotificationOptions>>().Value;
            http.BaseAddress = notification.BaseUrl;
            http.Timeout = AttemptTimeout;
        });
        return services;
    }
}
