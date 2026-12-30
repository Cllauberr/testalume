using System.ComponentModel.DataAnnotations;
using Testalume.Modules.Catalog;
using Testalume.Modules.TestCases.Domain;

namespace Testalume.Modules.TestCases;

/// <summary>Passo ordenado de um caso de teste.</summary>
public sealed record TestCaseStepDto
{
    [Range(1, 100)]
    public required int Order { get; init; }

    [Required, MaxLength(2000)]
    public required string Action { get; init; }

    [Required, MaxLength(2000)]
    public required string ExpectedResult { get; init; }
}

/// <summary>Detalhes tipados da TestCase Library.</summary>
public sealed record TestCaseDetailsDto : VersionDetailsDto, IValidatableObject
{
    [MaxLength(1000)]
    public required string? Objective { get; init; }

    public required TestCaseType? TestType { get; init; }

    public required TestCaseRisk? Risk { get; init; }

    [Required, MaxLength(25)]
    public required IReadOnlyList<string> Preconditions { get; init; }

    [Required, MinLength(1), MaxLength(100)]
    public required IReadOnlyList<TestCaseStepDto> Steps { get; init; }

    public required TestCasePriority Priority { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Objective is not null && string.IsNullOrWhiteSpace(Objective))
        {
            yield return new ValidationResult("The objective must not be blank; send null when there is none.", ["objective"]);
        }

        if (Preconditions is not null && Preconditions.Any(p => string.IsNullOrWhiteSpace(p) || p.Length > 1000))
        {
            yield return new ValidationResult("Each precondition must have 1 to 1000 characters.", ["preconditions"]);
        }

        if (Steps is not null && !Steps.Select((step, index) => step?.Order == index + 1).All(ok => ok))
        {
            yield return new ValidationResult("Steps must be ordered sequentially starting at 1.", ["steps"]);
        }
    }
}
