using System.ComponentModel.DataAnnotations;
using Testalume.Infrastructure.Api;
using Testalume.Modules.Catalog.Domain;

namespace Testalume.Modules.Catalog;

/// <summary>Detalhes próprios do módulo; cada módulo define o seu formato.</summary>
public abstract record VersionDetailsDto;

/// <summary>Registro de procedência. A API nunca acessa a URL.</summary>
public sealed record SourceDto : IValidatableObject
{
    [Required, MaxLength(2048), DataType(DataType.Url)]
    public required string Url { get; init; }

    [Required, MaxLength(200)]
    public required string Title { get; init; }

    [MaxLength(200)]
    public string? Publisher { get; init; }

    [MaxLength(200)]
    public string? Author { get; init; }

    public required DateTimeOffset AccessedAt { get; init; }

    [MaxLength(200)]
    public string? SourceVersion { get; init; }

    [MaxLength(200)]
    public string? License { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Uri.TryCreate(Url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            yield return new ValidationResult("The source URL must use http or https.", ["url"]);
        }
    }
}

/// <summary>Conteúdo editável de uma versão.</summary>
public sealed record VersionContentDto : IValidatableObject
{
    [Required, MaxLength(200)]
    public required string Title { get; init; }

    [MaxLength(2000)]
    public required string? Summary { get; init; }

    [Required, AllowedValues("pt-BR", "en-US")]
    public required string Language { get; init; }

    [MaxLength(500)]
    public required string? ChangeSummary { get; init; }

    [Required, ValidateRuntimeType]
    public required VersionDetailsDto Details { get; init; }

    [Required, MaxLength(20)]
    public required IReadOnlyList<SourceDto> Sources { get; init; }

    [Required, MaxLength(20)]
    public required IReadOnlyList<Guid> TermIds { get; init; }

    public required ContentOrigin Origin { get; init; }

    public required bool AiAssisted { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Sources is not null && Sources.Any(source => source is null))
        {
            yield return new ValidationResult("Sources must not contain null.", ["sources"]);
        }

        if (TermIds is not null && TermIds.Distinct().Count() != TermIds.Count)
        {
            yield return new ValidationResult("Terms must not repeat.", ["termIds"]);
        }
    }
}

/// <summary>Novo recurso com o primeiro rascunho.</summary>
public sealed record CreateResourceRequest
{
    [Required, KnownModule]
    public required string ModuleKey { get; init; }

    public required Guid CategoryId { get; init; }

    [Required]
    public required VersionContentDto InitialVersion { get; init; }
}

/// <summary>Categoria de um módulo.</summary>
public sealed record CategoryRequest
{
    [Required, MaxLength(100)]
    public required string Name { get; init; }

    [Required, MaxLength(100), RegularExpression("^[a-z0-9]+(-[a-z0-9]+)*$")]
    public required string Slug { get; init; }

    public required Guid? ParentCategoryId { get; init; }

    public required bool IsPublishable { get; init; }
}

/// <summary>Item da lista de categorias; <c>isPublishable</c> e <c>etag</c> só vêm com <c>includeUnpublished</c>.</summary>
public interface ICategoryItem;

public record CategoryResponse(Guid CategoryId, string Name, string Slug, Guid? ParentCategoryId) : ICategoryItem;

public sealed record CategoryAdminResponse(
    Guid CategoryId, string Name, string Slug, Guid? ParentCategoryId, bool IsPublishable, string Etag)
    : CategoryResponse(CategoryId, Name, Slug, ParentCategoryId);

/// <summary>Termo novo. O tipo não muda depois de criado.</summary>
public sealed record CreateTermRequest
{
    public required TermType Type { get; init; }

    [Required, MaxLength(100)]
    public required string Name { get; init; }

    [Required, MaxLength(100), RegularExpression("^[a-z0-9]+(-[a-z0-9]+)*$")]
    public required string Slug { get; init; }
}

public sealed record UpdateTermRequest
{
    [Required, MaxLength(100)]
    public required string Name { get; init; }

    [Required, MaxLength(100), RegularExpression("^[a-z0-9]+(-[a-z0-9]+)*$")]
    public required string Slug { get; init; }

    public required bool IsActive { get; init; }
}

/// <summary>Item da lista de termos; <c>isActive</c> e <c>etag</c> só vêm com <c>includeArchived</c>.</summary>
public interface ITermItem;

public record TermResponse(Guid TermId, TermType Type, string Name, string Slug) : ITermItem;

public sealed record TermAdminResponse(Guid TermId, TermType Type, string Name, string Slug, bool IsActive, string Etag)
    : TermResponse(TermId, Type, Name, Slug);

public sealed record PublicVersionResponse(
    int Number,
    string Title,
    string Slug,
    string? Summary,
    [property: AllowedValues("pt-BR", "en-US")] string Language,
    DateTimeOffset UpdatedAt);

public record ResourceListItemResponse(
    Guid ResourceId,
    [property: KnownModule] string ModuleKey,
    CategoryResponse Category,
    PublicVersionResponse Version);

public sealed record ResourceResponse(
    Guid ResourceId,
    string ModuleKey,
    CategoryResponse Category,
    PublicVersionResponse Version,
    VersionDetailsDto Details,
    IReadOnlyList<SourceDto> Sources,
    IReadOnlyList<TermResponse> Terms)
    : ResourceListItemResponse(ResourceId, ModuleKey, Category, Version);

/// <summary>Retorno editorial sem identificar o revisor.</summary>
public sealed record ReviewFeedbackResponse(ReviewDecision Decision, string? Comment, DateTimeOffset DecidedAt);

public sealed record VersionResponse(
    Guid ResourceId,
    int VersionNumber,
    VersionStatus VersionStatus,
    VersionContentDto Content,
    IReadOnlyList<TermResponse> Terms,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<ReviewFeedbackResponse> ReviewFeedback);

public sealed record ContributionItemResponse(
    Guid ResourceId,
    int VersionNumber,
    string Title,
    VersionStatus VersionStatus,
    Availability Availability,
    Guid? SubmissionId,
    AppealStatus? AppealStatus);

public sealed record SubmissionResponse(
    Guid SubmissionId, Guid ResourceId, int VersionNumber, VersionStatus VersionStatus, DateTimeOffset SubmittedAt);

public sealed record QueueItemResponse(
    Guid SubmissionId,
    Guid ResourceId,
    [property: KnownModule] string ModuleKey,
    int VersionNumber,
    string Title,
    DateTimeOffset SubmittedAt);

public sealed record ModerationSubmissionResponse(
    Guid SubmissionId,
    Guid ResourceId,
    int VersionNumber,
    VersionStatus VersionStatus,
    DateTimeOffset SubmittedAt,
    VersionContentDto Content,
    IReadOnlyList<TermResponse> Terms,
    bool CanDecide);

/// <summary>Comentário acionável.</summary>
public sealed record RequiredCommentRequest
{
    [Required, MaxLength(2000)]
    public required string Comment { get; init; }
}

/// <summary>Comentário opcional.</summary>
public sealed record OptionalCommentRequest
{
    [MaxLength(2000)]
    public string? Comment { get; init; }
}

/// <summary>Justificativa obrigatória.</summary>
public sealed record JustificationRequest
{
    [Required, MaxLength(2000)]
    public required string Justification { get; init; }
}

/// <summary>Bloqueio emergencial ligado a um incidente.</summary>
public sealed record EmergencyRequest
{
    [Required, MaxLength(2000)]
    public required string Justification { get; init; }

    [Required, MaxLength(100)]
    public required string IncidentReference { get; init; }
}

/// <summary>Resultado de uma apelação.</summary>
public sealed record AppealDecisionRequest
{
    [Required, AllowedValues("Accepted", "Denied")]
    public required string Decision { get; init; }

    [Required, MaxLength(2000)]
    public required string Reason { get; init; }
}

/// <summary>Aviso de conteúdo incorreto.</summary>
public sealed record ReportRequest
{
    public required ReportReason Reason { get; init; }

    [Required, MaxLength(1000)]
    public required string Comment { get; init; }
}

/// <summary>Encerramento de um aviso.</summary>
public sealed record ReportResolutionRequest
{
    [Required, AllowedValues("Resolved", "Dismissed")]
    public required string Resolution { get; init; }

    [MaxLength(2000)]
    public string? Note { get; init; }
}

public sealed record ReviewDecisionResponse(
    Guid SubmissionId, ReviewDecision Decision, VersionStatus ResultingVersionStatus, DateTimeOffset DecidedAt);

public sealed record AppealResponse(
    Guid AppealId,
    Guid ResourceId,
    Guid? SubmissionId,
    AppealTarget Target,
    AppealStatus Status,
    string Justification,
    DateTimeOffset CreatedAt);

public sealed record ReportResponse(
    Guid ReportId,
    Guid ResourceId,
    int VersionNumber,
    ReportReason Reason,
    string Comment,
    ReportStatus Status,
    DateTimeOffset CreatedAt);

public sealed record ReportQueueItemResponse(
    Guid ReportId,
    Guid ResourceId,
    string Title,
    int VersionNumber,
    int PublishedVersionNumber,
    ReportReason Reason,
    string Comment,
    DateTimeOffset CreatedAt);

public sealed record AvailabilityResponse(Guid ResourceId, Availability Availability, DateTimeOffset ChangedAt);

public sealed class SearchQuery : PageQuery, IValidatableObject
{
    [MaxLength(100)]
    public string? Q { get; init; }

    [KnownModule]
    public string? ModuleKey { get; init; }

    public Guid? CategoryId { get; init; }

    // Vetor, e não lista: a ligação da consulta não preenche uma lista que já tem valor inicial.
    [MaxLength(5)]
    public Guid[] TermId { get; init; } = [];

    [AllowedValues(null, "pt-BR", "en-US")]
    public string? Language { get; init; }

    [AllowedValues("updatedAtDesc", "titleAsc")]
    public string Sort { get; init; } = "updatedAtDesc";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (TermId.Distinct().Count() != TermId.Length)
        {
            yield return new ValidationResult("Terms must not repeat.", [nameof(TermId)]);
        }
    }
}

public sealed class ContributionQuery : PageQuery
{
    public VersionStatus? VersionStatus { get; init; }
}

public sealed class QueueQuery : PageQuery
{
    [KnownModule]
    public string? ModuleKey { get; init; }
}

public sealed class CategoryQuery : PageQuery
{
    public bool IncludeUnpublished { get; init; }
}

public sealed class TermQuery : PageQuery
{
    public TermType? Type { get; init; }

    public bool IncludeArchived { get; init; }
}
