using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Testalume.Infrastructure.Api;

/// <summary>Publica no Swagger o que o Swashbuckle não deduz dos tipos.</summary>
internal sealed class ContractSchemaFilter : ISchemaFilter
{
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        if (context.MemberInfo?.GetCustomAttribute<AllowedValuesAttribute>() is { } allowed)
        {
            schema.Enum = [.. allowed.Values.OfType<string>().Select(value => new OpenApiString(value))];
        }

        // A serialização escreve todos os campos da resposta, inclusive os nulos.
        if (context.MemberInfo is null && context.Type.Name.Contains("Response", StringComparison.Ordinal))
        {
            schema.Required = schema.Properties.Keys.ToHashSet();
        }
    }
}

/// <summary>Marca o corpo como obrigatório quando a API recusa a requisição sem ele.</summary>
internal sealed class RequiredBodyFilter : IRequestBodyFilter
{
    public void Apply(OpenApiRequestBody requestBody, RequestBodyFilterContext context) =>
        requestBody.Required = context.BodyParameterDescription.IsRequired;
}
