using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using VKeeper.Aplicacao.Categorias;
using VKeeper.Aplicacao.Notas;
using VKeeper.Aplicacao.Notas.Colaboradores;

namespace VKeeper.Aplicacao;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);
        services.AddScoped<ICategoryService, CategoryService>();
        services.AddScoped<INoteService, NoteService>();
        services.AddScoped<INoteCollaboratorService, NoteCollaboratorService>();
        return services;
    }
}
