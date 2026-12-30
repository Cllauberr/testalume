using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Testalume.Modules.Catalog;

public static class CatalogModule
{
    public static IServiceCollection AddCatalogModule(this IServiceCollection services)
    {
        services.AddScoped<CategoryService>();
        services.AddScoped<TermService>();
        services.AddScoped<AuthoringService>();
        services.AddScoped<ReviewService>();
        services.AddScoped<AppealService>();
        services.AddScoped<ReportService>();
        services.AddScoped<AvailabilityService>();
        services.AddScoped<PublicCatalogService>();

        services.AddSingleton<ContentMapper>();
        services.AddSingleton(provider => new ModuleKeys(provider.GetServices<ContentModule>().Select(m => m.Key)));
        services.AddOptions<JsonOptions>().Configure<IEnumerable<ContentModule>>(
            (options, modules) => options.JsonSerializerOptions.AddVersionDetails(modules));
        services.Configure<SwaggerGenOptions>(options => options.SchemaFilter<VersionDetailsSchemaFilter>());
        return services;
    }
}
