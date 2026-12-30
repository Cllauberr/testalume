using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;
using Testalume.Infrastructure.Api;

namespace Testalume.Modules.Catalog;

/// <summary>Campo <c>details</c>: o valor de <c>kind</c> escolhe o formato entre os módulos registrados.</summary>
internal static class VersionDetailsFormat
{
    public const string Discriminator = "kind";

    public static void AddVersionDetails(this JsonSerializerOptions options, IEnumerable<ContentModule> modules)
    {
        options.AllowOutOfOrderMetadataProperties = true;
        options.TypeInfoResolver = options.TypeInfoResolver!.WithAddedModifier(type =>
        {
            if (type.Type != typeof(VersionDetailsDto))
            {
                return;
            }

            // Sem kind, o padrão para um tipo abstrato é NotSupportedException, que viraria erro 500.
            type.CreateObject = () => throw new MissingFieldsException([Discriminator]);
            type.PolymorphismOptions = new JsonPolymorphismOptions
            {
                TypeDiscriminatorPropertyName = Discriminator,
                UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization
            };
            foreach (var module in modules)
            {
                type.PolymorphismOptions.DerivedTypes.Add(new JsonDerivedType(module.DetailsType, module.Kind));
            }
        });
    }
}

/// <summary>Publica no Swagger os formatos de <c>details</c>, que vêm do registro e não dos tipos.</summary>
internal sealed class VersionDetailsSchemaFilter(IEnumerable<ContentModule> modules) : ISchemaFilter
{
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        if (context.Type == typeof(VersionDetailsDto) && context.MemberInfo is null)
        {
            var formats = modules.ToDictionary(
                m => m.Kind, m => context.SchemaGenerator.GenerateSchema(m.DetailsType, context.SchemaRepository));
            schema.OneOf = [.. formats.Values];
            // Os campos são de cada formato; proibi-los aqui recusaria todo details válido.
            schema.AdditionalPropertiesAllowed = true;
            schema.Discriminator = new OpenApiDiscriminator
            {
                PropertyName = VersionDetailsFormat.Discriminator,
                Mapping = formats.ToDictionary(f => f.Key, f => f.Value.Reference.ReferenceV3)
            };
        }
        else if (modules.FirstOrDefault(m => m.DetailsType == context.Type) is { } module)
        {
            schema.Properties.Add(VersionDetailsFormat.Discriminator, new OpenApiSchema
            {
                Type = "string",
                Enum = [new OpenApiString(module.Kind)]
            });
            schema.Required.Add(VersionDetailsFormat.Discriminator);
        }
    }
}
