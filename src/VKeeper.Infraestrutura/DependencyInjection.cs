using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using VKeeper.Aplicacao.Comum;
using VKeeper.Dominio.Interfaces;
using VKeeper.Infraestrutura.Identity;
using VKeeper.Infraestrutura.Persistencia;
using VKeeper.Infraestrutura.Repositorios;
using VKeeper.Infraestrutura.Servicos;

namespace VKeeper.Infraestrutura;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        bool allowDevelopmentEmailFallback = false)
    {
        services.AddDbContext<VKeeperDbContext>((serviceProvider, options) =>
        {
            var resolvedConfiguration = serviceProvider.GetRequiredService<IConfiguration>();
            var connectionString = resolvedConfiguration.GetConnectionString("DefaultConnection") ?? string.Empty;
            options.UseSqlServer(connectionString, sqlOptions =>
            {
                sqlOptions.EnableRetryOnFailure(
                    maxRetryCount: 5,
                    maxRetryDelay: TimeSpan.FromSeconds(30),
                    errorNumbersToAdd: null);
            });
        });

        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<INoteRepository, NoteRepository>();
        services.AddScoped<ICategoryRepository, CategoryRepository>();
        services.AddScoped<IUserLookupService, UserLookupService>();
        services.AddSingleton<IDateTimeProvider, SystemDateTimeProvider>();

        services.Configure<EmailDeliveryOptions>(options =>
        {
            options.AllowDevelopmentLogFallback = allowDevelopmentEmailFallback;
        });
        services.AddScoped<IEmailService, SmtpEmailService>();

        return services;
    }
}
