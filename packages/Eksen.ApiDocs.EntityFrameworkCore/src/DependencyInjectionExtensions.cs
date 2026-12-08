using Eksen.ApiDocs;
using Eksen.ApiDocs.EntityFrameworkCore;
using Eksen.EntityFrameworkCore;

#pragma warning disable IDE0130

namespace Microsoft.Extensions.DependencyInjection;

public static class ApiDocsEntityFrameworkCoreExtensions
{
    public static IServiceCollection AddEksenApiDocsEntityFrameworkCore<TDbContext>(this IServiceCollection services)
        where TDbContext : EksenDbContext
    {
        services.AddScoped<IApiDocProfileRepository, EfCoreApiDocProfileRepository<TDbContext>>();
        services.AddScoped<IApiDocSectionRepository, EfCoreApiDocSectionRepository<TDbContext>>();
        return services;
    }
}
