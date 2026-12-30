using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Testalume.Infrastructure.Api;

/// <summary>Campos obrigatórios que faltaram em um objeto do corpo; o leitor de JSON preenche o caminho do objeto.</summary>
internal sealed class MissingFieldsException(IReadOnlyList<string> fields) : JsonException
{
    public IReadOnlyList<string> Fields { get; } = fields;
}

/// <summary>
/// Confere os membros <c>required</c> no lugar do leitor de JSON, que só informa os ausentes em um texto com o nome da
/// classe e, quando são muitos, cortado.
/// </summary>
internal static class RequiredFields
{
    public static void AddRequiredFields(this JsonSerializerOptions options) =>
        options.TypeInfoResolver = options.TypeInfoResolver!.WithAddedModifier(type =>
        {
            var required = type.Properties.Where(p => p.IsRequired).ToList();
            if (required.Count == 0)
            {
                return;
            }

            var receivedByObject = new ConditionalWeakTable<object, HashSet<string>>();
            foreach (var property in required)
            {
                var set = property.Set!;
                property.IsRequired = false;
                property.Set = (target, value) =>
                {
                    receivedByObject.GetOrCreateValue(target).Add(property.Name);
                    set(target, value);
                };
            }

            type.OnDeserialized = target =>
            {
                var received = receivedByObject.GetOrCreateValue(target);
                var missing = required.Select(p => p.Name).Where(name => !received.Contains(name)).ToList();
                if (missing.Count > 0)
                {
                    throw new MissingFieldsException(missing);
                }
            };
        });

    /// <summary>Troca o erro do objeto por um erro em cada campo ausente, com o caminho completo.</summary>
    public static void NameMissing(ActionContext context)
    {
        var modelState = context.ModelState;
        foreach (var (key, entry) in modelState.ToList())
        {
            if (entry!.Errors.Select(e => e.Exception).OfType<MissingFieldsException>().FirstOrDefault() is not { } exception)
            {
                continue;
            }

            modelState.Remove(key);
            // O corpo recusado também conta como parâmetro ausente, com o nome que ele tem no método.
            foreach (var body in context.ActionDescriptor.Parameters.Where(p => p.BindingInfo?.BindingSource == BindingSource.Body))
            {
                modelState.Remove(body.Name);
            }

            foreach (var field in exception.Fields)
            {
                modelState.AddModelError($"{exception.Path}.{field}"["$.".Length..], $"The {field} field is required.");
            }
        }
    }
}
