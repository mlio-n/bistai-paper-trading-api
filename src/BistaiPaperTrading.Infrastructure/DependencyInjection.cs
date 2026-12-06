using BistaiPaperTrading.Application.Common;
using BistaiPaperTrading.Application.Services;
using BistaiPaperTrading.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BistaiPaperTrading.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddPaperTradingServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");

        services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName)));

        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<IdempotencyExecutor>();
        services.AddScoped<AccountService>();
        services.AddScoped<TradingService>();

        return services;
    }
}
