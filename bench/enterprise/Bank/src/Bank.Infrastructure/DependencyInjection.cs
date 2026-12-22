using Bank.Application;
using Microsoft.Extensions.DependencyInjection;

namespace Bank.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddBankInfrastructure(this IServiceCollection services, Action<InfrastructureOptions>? configure = null)
    {
        var options = new InfrastructureOptions();
        configure?.Invoke(options);
        services.AddSingleton(options);
        services.AddSingleton<IClock, Clock>();
        services.AddSingleton<ICustomerRepository, InMemoryCustomerRepository>();
        services.AddSingleton<IAccountRepository, InMemoryAccountRepository>();
        services.AddSingleton<ILedger, InMemoryLedger>();
        services.AddSingleton<InMemoryNotificationSender>();
        services.AddSingleton<INotificationSender>(sp => sp.GetRequiredService<InMemoryNotificationSender>());
        services.AddSingleton<IExchangeRates, StaticExchangeRates>();
        foreach (string product in Bank.Application.DependencyInjection.ProductCodes)
        {
            services.AddSingleton<IContractRepository>(sp => new InMemoryContractRepository(product, sp.GetRequiredService<InfrastructureOptions>()));
        }

        return services;
    }
}
