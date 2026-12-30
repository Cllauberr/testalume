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
                options.ModelMetadataDetailsProviders.Add(new RefusedCharacterMetadataProvider());
                options.ModelBinderProviders.Insert(0, new ExactOptionModelBinderProvider());
            })
            .AddJsonOptions(options =>
            {
                options.AllowInputFormatterExceptionMessages = false;
                options.JsonSerializerOptions.NumberHandling = JsonNumberHandling.Strict;
                options.JsonSerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
                options.JsonSerializerOptions.Converters.Add(new ExactEnumJsonConverterFactory());
                options.JsonSerializerOptions.AddRequiredFields();
            })
            .ConfigureApiBehaviorOptions(options =>
            {
                var createResponse = options.InvalidModelStateResponseFactory;
                options.InvalidModelStateResponseFactory = context =>
                {
                    RequiredFields.NameMissing(context);
                    return createResponse(context);
                };
            });

        services.AddProblemDetails(options => options.CustomizeProblemDetails = ProblemDetailsDefaults.Apply);
        services.AddExceptionHandler<ApiExceptionHandler>();
        return services;
    }
}

/// <summary>
/// Recusa em todo texto recebido o caractere nulo, que o PostgreSQL não armazena nem compara, e U+FFFE, que não é um
/// caractere e faz <see cref="string.Normalize()"/> lançar exceção.
/// </summary>
internal sealed class RefusedCharacterMetadataProvider : IValidationMetadataProvider
{
    public void CreateValidationMetadata(ValidationMetadataProviderContext context)
    {
        if (context.Key.ModelType == typeof(string))
        {
            context.ValidationMetadata.ValidatorMetadata.Add(new RefusedCharacterAttribute());
        }
    }

    private sealed class RefusedCharacterAttribute() : ValidationAttribute("The field {0} must not contain the characters U+0000 or U+FFFE.")
    {
        public override bool IsValid(object? value) => value is not string text || !text.AsSpan().ContainsAny('\0', '\uFFFE');
    }
}
