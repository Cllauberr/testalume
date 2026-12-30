using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Testalume.Modules;

namespace Testalume.Infrastructure.Api;

/// <summary>
/// Lê e grava enum só pelo nome exato. O conversor padrão também aceita nomes combinados por vírgula e outra grafia.
/// </summary>
internal sealed class ExactEnumJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(typeToConvert))!;

    private sealed class Converter<T> : JsonConverter<T> where T : struct, Enum
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.GetString() is { } name && Enum.IsDefined(typeof(T), name) ? Enum.Parse<T>(name) : throw new JsonException();

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }
}

/// <summary>
/// A mesma regra na consulta, para enum e texto de lista fechada. O padrão trata vazio como ausente, lê só o primeiro
/// valor repetido e aceita número em enum.
/// </summary>
internal sealed class ExactOptionModelBinderProvider : IModelBinderProvider, IModelBinder
{
    public IModelBinder? GetBinder(ModelBinderProviderContext context) =>
        context.Metadata.IsEnum || context.Metadata.ValidatorMetadata.Any(v => v is AllowedValuesAttribute or KnownModuleAttribute)
            ? this
            : null;

    public Task BindModelAsync(ModelBindingContext bindingContext)
    {
        var values = bindingContext.ValueProvider.GetValue(bindingContext.ModelName);
        if (values == ValueProviderResult.None)
        {
            return Task.CompletedTask;
        }

        bindingContext.ModelState.SetModelValue(bindingContext.ModelName, values);
        var metadata = bindingContext.ModelMetadata;
        // Valores repetidos viram um texto com vírgulas, que nenhuma lista contém. ToString descartaria os vazios.
        var name = string.Join(',', values.Values.ToArray());
        if (!metadata.IsEnum)
        {
            // A validação do próprio campo confere a lista.
            bindingContext.Result = ModelBindingResult.Success(name);
        }
        else if (Enum.IsDefined(metadata.UnderlyingOrModelType, name))
        {
            bindingContext.Result = ModelBindingResult.Success(Enum.Parse(metadata.UnderlyingOrModelType, name));
        }
        else
        {
            bindingContext.ModelState.TryAddModelError(
                bindingContext.ModelName,
                metadata.ModelBindingMessageProvider.AttemptedValueIsInvalidAccessor(name, metadata.GetDisplayName()));
        }

        return Task.CompletedTask;
    }
}
