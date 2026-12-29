using System.Text.Json.Nodes;

namespace Testalume.IntegrationTests;

/// <summary>
/// Reduz um documento OpenAPI (3.0 ou 3.1) a uma linha por parâmetro, corpo, resposta de sucesso e campo,
/// sem os nomes dos esquemas. Limites de tamanho, descrições, cabeçalhos de resposta e erros ficam de fora.
/// </summary>
internal static class OpenApiDescription
{
    private static readonly string[] Methods = ["get", "post", "put", "delete", "patch"];

    public static IEnumerable<(string Name, JsonNode Path, JsonNode Operation)> Operations(JsonObject document) =>
        from path in document["paths"]!.AsObject()
        from member in path.Value!.AsObject()
        where Methods.Contains(member.Key)
        select ($"{member.Key.ToUpperInvariant()} {path.Key}", path.Value!, member.Value!);

    public static Dictionary<string, string> Describe(JsonObject document)
    {
        var lines = new Dictionary<string, string>();
        foreach (var (name, path, operation) in Operations(document))
        {
            foreach (var item in List(path["parameters"]).Concat(List(operation["parameters"])))
            {
                var parameter = Resolve(document, item!);
                var location = (string)parameter["in"]!;
                // Nomes de cabeçalho não diferenciam maiúsculas.
                var parameterName = location == "header"
                    ? ((string)parameter["name"]!).ToLowerInvariant()
                    : (string)parameter["name"]!;
                AddSchema($"{name} | {location} {parameterName}", parameter["schema"], IsTrue(parameter["required"]));
            }

            if (operation["requestBody"] is { } bodyNode)
            {
                var body = Resolve(document, bodyNode);
                AddSchema($"{name} | corpo", JsonSchema(body), IsTrue(body["required"]));
            }

            foreach (var (status, response) in operation["responses"]!.AsObject().Where(r => r.Key.StartsWith('2')))
            {
                var key = $"{name} | resposta {status}";
                var resolved = Resolve(document, response!);
                if (resolved["content"] is null)
                {
                    lines.Add(key, "sem corpo");
                }
                else
                {
                    AddSchema(key, JsonSchema(resolved), required: true);
                }
            }
        }

        return lines;

        void AddSchema(string key, JsonNode? node, bool required)
        {
            var schema = node is null ? [] : Resolve(document, node);
            var values = schema["const"] is { } constant ? [constant] : List(schema["enum"]).ToList();
            var types = List(schema["type"]).Select(type => (string)type!).ToList();
            // No 3.1, null só é aceito se também estiver no enum.
            var nullable = IsTrue(schema["nullable"]) || (types.Remove("null") && (values.Count == 0 || values.Contains(null)));
            var options = List(schema["oneOf"] ?? schema["anyOf"]).ToList();

            var line = new List<string>
            {
                options.Count > 0 ? $"uma de {options.Count} opções" : types.Count > 0 ? string.Join('|', types) : "tipo não informado"
            };
            if (schema["format"] is { } format)
            {
                line.Add($"formato {format}");
            }

            if (values.Count > 0)
            {
                line.Add($"valores [{string.Join(", ", values.Where(value => value is not null).Select(value => value!.ToString()).Order())}]");
            }

            if (nullable)
            {
                line.Add("aceita null");
            }

            line.Add(required ? "obrigatório" : "opcional");
            lines.Add(key, string.Join(", ", line));

            var requiredNames = List(schema["required"]).Select(field => (string)field!).ToHashSet();
            var properties = schema["properties"] as JsonObject ?? [];
            foreach (var field in properties.Select(property => property.Key).Union(requiredNames))
            {
                AddSchema($"{key}.{field}", properties[field], requiredNames.Contains(field));
            }

            if (schema["items"] is { } items)
            {
                AddSchema($"{key}[]", items, required: true);
            }

            if (schema["additionalProperties"] is JsonObject entries)
            {
                AddSchema($"{key}{{}}", entries, required: true);
            }

            for (var i = 0; i < options.Count; i++)
            {
                AddSchema($"{key}<opção {i + 1}>", options[i], required: true);
            }
        }
    }

    private static JsonNode? JsonSchema(JsonObject bodyOrResponse) =>
        bodyOrResponse["content"]?["application/json"]?["schema"];

    private static bool IsTrue(JsonNode? node) => node is not null && (bool)node;

    private static IEnumerable<JsonNode?> List(JsonNode? node) =>
        node as IEnumerable<JsonNode?> ?? (node is null ? Array.Empty<JsonNode?>() : new[] { node });

    /// <summary>Junta em um só objeto o nó, o alvo do $ref e as partes do allOf.</summary>
    private static JsonObject Resolve(JsonObject document, JsonNode node)
    {
        var merged = node.DeepClone().AsObject();
        var parts = List(node["allOf"]).ToList();
        if ((string?)node["$ref"] is { } reference)
        {
            parts.Add(reference.TrimStart('#', '/').Split('/').Aggregate((JsonNode)document, (current, name) => current[name]!));
        }

        merged.Remove("allOf");
        merged.Remove("$ref");
        foreach (var part in parts)
        {
            foreach (var (name, value) in Resolve(document, part!))
            {
                switch (merged[name])
                {
                    case null:
                        merged[name] = value?.DeepClone();
                        break;
                    case JsonObject properties when name == "properties":
                        foreach (var (field, schema) in value!.AsObject())
                        {
                            properties[field] = schema?.DeepClone();
                        }

                        break;
                    case JsonArray required when name == "required":
                        foreach (var field in value!.AsArray())
                        {
                            required.Add(field?.DeepClone());
                        }

                        break;
                }
            }
        }

        return merged;
    }
}
