using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;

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

/// <summary>A mesma regra para enum na consulta, onde o padrão aceita ainda número e trata vazio como ausente.</summary>
internal sealed class ExactEnumModelBinderProvider : IModelBinderProvider, IModelBinder
{
    public IModelBinder? GetBinder(ModelBinderProviderContext context) => context.Metadata.IsEnum ? this : null;

    public Task BindModelAsync(ModelBindingContext bindingContext)
    {
        var values = bindingContext.ValueProvider.GetValue(bindingContext.ModelName);
        if (values == ValueProviderResult.None)
        {
            return Task.CompletedTask;
        }

        bindingContext.ModelState.SetModelValue(bindingContext.ModelName, values);
        var metadata = bindingContext.ModelMetadata;
        var name = values.ToString();
        if (Enum.IsDefined(metadata.UnderlyingOrModelType, name))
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

/// <summary>Mantém o texto vazio da consulta, para que as listas de valores aceitos o recusem.</summary>
internal sealed class KeepEmptyStringMetadataProvider : IDisplayMetadataProvider
{
    public void CreateDisplayMetadata(DisplayMetadataProviderContext context)
    {
        if (context.Key.ModelType == typeof(string))
        {
            context.DisplayMetadata.ConvertEmptyStringToNull = false;
        }
    }
}
