using Shared.Exceptions;

namespace Api.ServiceCollectionExtensions;

public static class CorsPolicy
{
    public static IServiceCollection AddCorsPolicy(this IServiceCollection services, IConfiguration configuration)
    {
        string[] allowedOrigins = GetAllowedOrigins(configuration);

        services.AddCors(options =>
        {
            options.AddDefaultPolicy(policy =>
            {
                policy.WithOrigins(allowedOrigins)
                    .AllowAnyHeader()
                    .AllowAnyMethod()
                    .AllowCredentials();
            });
        });

        return services;
    }

    public static string[] GetAllowedOrigins(IConfiguration configuration)
    {
        string? clientUrl = configuration.GetValue<string>("ClientUrl");

        if (clientUrl is null) throw new ConfigurationException("No allowed origins provided!");

        return
        [
            $"https://{clientUrl}",
            $"https://www.{clientUrl}",
            $"http://{clientUrl}",
            $"http://www.{clientUrl}"
        ];
    }
}
