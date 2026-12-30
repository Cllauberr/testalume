using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Testalume.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed partial class OpenApiContractTests(ApiFactory factory)
{
    // O Swagger descreve a ligação dos parâmetros, não a verificação feita depois dela. Validar na ligação
    // trocaria o status que o contrato promete. Uma exceção que deixa de ocorrer também falha o teste.
    private static readonly string[] KnownDifferences =
    [
        // Sem If-Match a API responde 428, e não 400.
        Difference("PUT /api/v1/resources/{resourceId}/versions/{versionNumber} | header if-match",
            "string, obrigatório", "string, opcional"),
        Difference("POST /api/v1/resources/{resourceId}/versions/{versionNumber}/submissions | header if-match",
            "string, obrigatório", "string, opcional"),
        Difference("PUT /api/v1/taxonomies/{moduleKey}/categories/{categoryId} | header if-match",
            "string, obrigatório", "string, opcional"),
        Difference("PUT /api/v1/terms/{termId} | header if-match",
            "string, obrigatório", "string, opcional"),
        // Módulo desconhecido na rota responde 404, e não 400.
        Difference("GET /api/v1/taxonomies/{moduleKey}/categories | path moduleKey",
            "string, valores [test-case-library], obrigatório", "string, obrigatório"),
        Difference("POST /api/v1/taxonomies/{moduleKey}/categories | path moduleKey",
            "string, valores [test-case-library], obrigatório", "string, obrigatório"),
        Difference("PUT /api/v1/taxonomies/{moduleKey}/categories/{categoryId} | path moduleKey",
            "string, valores [test-case-library], obrigatório", "string, obrigatório")
    ];

    [Fact]
    public void Implemented_routes_match_the_openapi_contract()
    {
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<ControllerActionDescriptor>() is not null)
            .Where(e => e.RoutePattern.RawText!.TrimStart('/').StartsWith("api/v1/", StringComparison.Ordinal))
            .SelectMany(e => e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods
                .Select(method => $"{method} /{RouteConstraint().Replace(e.RoutePattern.RawText!.TrimStart('/'), "}")}"))
            .Order();

        Assert.Equal(OpenApiDescription.Operations(ReadContract()).Select(o => o.Name).Order(), endpoints);
    }

    [Fact]
    public async Task Implemented_schemas_match_the_openapi_contract()
    {
        var swagger = await factory.CreateClient().GetFromJsonAsync<JsonObject>("/swagger/v1/swagger.json");
        var contract = OpenApiDescription.Describe(ReadContract());
        var api = OpenApiDescription.Describe(swagger!);

        var differences = contract.Keys.Union(api.Keys)
            .Where(key => contract.GetValueOrDefault(key) != api.GetValueOrDefault(key))
            .Select(key => Difference(key, contract.GetValueOrDefault(key), api.GetValueOrDefault(key)))
            .ToList();

        var problems = differences.Except(KnownDifferences).Order()
            .Concat(KnownDifferences.Except(differences).Select(known => $"Exceção que não ocorre mais: {known}"))
            .ToList();
        Assert.True(problems.Count == 0, $"API e contrato divergem:\n{string.Join('\n', problems)}");
    }

    private static string Difference(string key, string? contract, string? api) =>
        $"{key}: contrato = {contract ?? "ausente"}; API = {api ?? "ausente"}";

    private static JsonObject ReadContract()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "contracts")))
        {
            directory = directory.Parent;
        }

        using var file = File.OpenText(Path.Combine(directory!.FullName, "contracts", "testalume-api-v1.draft.yaml"));
        var yaml = new YamlStream();
        yaml.Load(file);
        return ToJson(yaml.Documents[0].RootNode)!.AsObject();
    }

    // Números ficam como texto: nenhum valor numérico é comparado.
    private static JsonNode? ToJson(YamlNode node) => node switch
    {
        YamlMappingNode map => new JsonObject(map.Children.Select(
            pair => KeyValuePair.Create(((YamlScalarNode)pair.Key).Value!, ToJson(pair.Value)))),
        YamlSequenceNode list => new JsonArray([.. list.Children.Select(ToJson)]),
        YamlScalarNode { Style: ScalarStyle.Plain, Value: "null" } => null,
        YamlScalarNode { Style: ScalarStyle.Plain, Value: "true" or "false" } scalar => scalar.Value == "true",
        YamlScalarNode scalar => scalar.Value,
        _ => throw new NotSupportedException($"YAML {node.NodeType}")
    };

    [GeneratedRegex(@":[^{}]*(\([^)]*\))?\}")]
    private static partial Regex RouteConstraint();
}
