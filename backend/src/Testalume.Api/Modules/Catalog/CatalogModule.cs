namespace Testalume.Modules.Catalog;

public static class CatalogModule
{
    public static IServiceCollection AddCatalogModule(this IServiceCollection services)
    {
        services.AddScoped<CategoryService>();
        services.AddScoped<AuthoringService>();
        services.AddScoped<ReviewService>();
        services.AddScoped<AppealService>();
        services.AddScoped<AvailabilityService>();
        services.AddScoped<PublicCatalogService>();
        return services;
    }
}
