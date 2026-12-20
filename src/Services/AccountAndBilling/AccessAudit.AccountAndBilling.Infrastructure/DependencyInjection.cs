using AccessAudit.AccountAndBilling.Application.Ports;
using AccessAudit.AccountAndBilling.Infrastructure.Acl;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AccessAudit.AccountAndBilling.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpClient<HttpPaymentGatewayAdapter>(client =>
        {
            client.BaseAddress = new Uri(configuration["PaymentGateway:BaseUrl"]
                ?? throw new InvalidOperationException("Missing setting 'PaymentGateway:BaseUrl'."));
            client.Timeout = TimeSpan.FromSeconds(10);
            // The key is a secret: supply it with user-secrets or PaymentGateway__ApiKey, never in appsettings.json.
            if (configuration["PaymentGateway:ApiKey"] is { Length: > 0 } apiKey)
                client.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
        });
        services.AddSingleton<PaymentGatewayTranslator>();
        services.AddTransient<IPaymentGatewayPort, PaymentGatewayAcl>();
        return services;
    }
}
