using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;

namespace Testalume.Infrastructure.Api;

public static class ApiSetup
{
    public static IServiceCollection AddApiConventions(this IServiceCollection services)
    {
        services.AddControllers(options =>
            {
                options.ModelMetadataDetailsProviders.Add(new SystemTextJsonValidationMetadataProvider());
                options.ModelMetadataDetailsProviders.Add(new NoNullCharacterMetadataProvider());
                options.ModelMetadataDetailsProviders.Add(new KeepEmptyStringMetadataProvider());
                options.ModelBinderProviders.Insert(0, new ExactEnumModelBinderProvider());
            })
            .AddJsonOptions(options =>
            {
                options.AllowInputFormatterExceptionMessages = false;
                options.JsonSerializerOptions.NumberHandling = JsonNumberHandling.Strict;
                options.JsonSerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
                options.JsonSerializerOptions.Converters.Add(new ExactEnumJsonConverterFactory());
            });

        services.AddProblemDetails(options => options.CustomizeProblemDetails = ProblemDetailsDefaults.Apply);
        services.AddExceptionHandler<ApiExceptionHandler>();
        return services;
    }
}

/// <summary>Recusa o caractere nulo em todo texto recebido; o PostgreSQL não o armazena nem o compara.</summary>
internal sealed class NoNullCharacterMetadataProvider : IValidationMetadataProvider
{
    public void CreateValidationMetadata(ValidationMetadataProviderContext context)
    {
        if (context.Key.ModelType == typeof(string))
        {
            context.ValidationMetadata.ValidatorMetadata.Add(new NoNullCharacterAttribute());
        }
    }

    private sealed class NoNullCharacterAttribute() : ValidationAttribute("The field {0} must not contain the null character.")
    {
        public override bool IsValid(object? value) => value is not string text || !text.Contains('\0');
    }
}
