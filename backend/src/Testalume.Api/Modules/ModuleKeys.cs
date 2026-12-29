using System.ComponentModel.DataAnnotations;

namespace Testalume.Modules;

/// <summary>Chaves dos módulos de conteúdo registrados.</summary>
public sealed class ModuleKeys(IEnumerable<string> keys)
{
    public IReadOnlyList<string> All { get; } = [.. keys];

    public bool IsKnown(string? moduleKey) => moduleKey is not null && All.Contains(moduleKey);
}

/// <summary>Aceita só a chave de um módulo registrado; a ausência fica a cargo de <see cref="RequiredAttribute"/>.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class KnownModuleAttribute : ValidationAttribute
{
    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext) =>
        value is null || validationContext.GetRequiredService<ModuleKeys>().IsKnown(value as string)
            ? ValidationResult.Success
            : new ValidationResult($"The field {validationContext.DisplayName} is not a known module.");
}
