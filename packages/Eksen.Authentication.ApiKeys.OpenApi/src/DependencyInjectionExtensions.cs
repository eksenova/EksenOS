using Eksen.Authentication.ApiKeys;
using Eksen.Authentication.ApiKeys.AspNetCore;
using Eksen.Authentication.ApiKeys.OpenApi;
using Eksen.OpenApi.Security;
using Eksen.ValueObjects.Entities;

#pragma warning disable IDE0130

namespace Microsoft.Extensions.DependencyInjection;

public static class DependencyInjectionExtensions
{
    extension(IEksenApiKeyBuilder builder)
    {
        public IEksenApiKeyBuilder AddOpenApiSecurityScheme<TApiKey, TId>(
            EksenApiKeyAspNetCoreOptions<TApiKey, TId> options,
            Action<ApiKeyOpenApiOptions>? configure = null)
            where TApiKey : class, IEksenApiKey<TId>
            where TId : IEntityId<TId, System.Ulid>
        {
            var services = builder.Services;
            var openApiOptions = new ApiKeyOpenApiOptions();
            configure?.Invoke(openApiOptions);

            services.AddSingleton(options);
            services.AddSingleton(openApiOptions);
            services.AddOpenApiSecuritySchemeProvider<ApiKeySecuritySchemeProvider<TApiKey, TId>>();

            return builder;
        }
    }
}
