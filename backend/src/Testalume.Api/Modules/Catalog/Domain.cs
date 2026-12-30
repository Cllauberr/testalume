namespace Testalume.Modules.Catalog.Domain;

public enum VersionStatus { Draft, InReview, ChangesRequested, Rejected, Published }

public enum Availability { Active, Archived, EmergencyBlocked }

public enum ContentOrigin { Original, External }

public enum ReviewDecision { ChangesRequested, Approved, Rejected }

public enum AppealTarget { Rejection, Archival }

public enum AppealStatus { Pending, Accepted, Denied }

public enum ReportReason { Incorrect, Outdated, SourceProblem, Other }

public enum ReportStatus { Open, Resolved, Dismissed }

public enum TermType { Tag, Technology, Vendor }

public sealed class Category
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string ModuleKey { get; init; }
    public required string Name { get; set; }
    public required string Slug { get; set; }
    public Guid? ParentCategoryId { get; set; }
    public bool IsPublishable { get; set; }
    public Guid Revision { get; set; } = Guid.NewGuid();
}

/// <summary>Tag, tecnologia ou fornecedor do vocabulário comum a todos os módulos.</summary>
public sealed class TaxonomyTerm
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required TermType Type { get; init; }
    public required string Name { get; set; }
    /// <summary>Nome normalizado para a busca; muda junto com <see cref="Name"/>.</summary>
    public required string SearchName { get; set; }
    public required string Slug { get; set; }
    public bool IsActive { get; set; } = true;
    public Guid Revision { get; set; } = Guid.NewGuid();
}

public sealed class CatalogResource
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string ModuleKey { get; init; }
    public required Guid CategoryId { get; init; }
    public Category? Category { get; init; }
    public Availability Availability { get; set; }
    public Availability? AvailabilityBeforeBlock { get; set; }
    public int? PublishedVersionNumber { get; set; }
    public required DateTimeOffset CreatedAt { get; init; }
    public Guid Revision { get; set; } = Guid.NewGuid();
}

public sealed class ResourceVersion
{
    public required Guid ResourceId { get; init; }
    public CatalogResource? Resource { get; init; }
    public required int Number { get; init; }
    public VersionStatus Status { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? Summary { get; set; }
    public string Language { get; set; } = string.Empty;
    public ContentOrigin Origin { get; set; }
    public bool AiAssisted { get; set; }
    public string? ChangeSummary { get; set; }
    public VersionDetails? Details { get; set; }
    public VersionSearchText? SearchText { get; set; }
    public List<VersionSource> Sources { get; set; } = [];
    public List<TaxonomyTerm> Terms { get; set; } = [];
    public required DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public Guid Revision { get; set; } = Guid.NewGuid();
    public List<VersionContributor> Contributors { get; init; } = [];
}

/// <summary>Conteúdo próprio do módulo, um por versão. Cada módulo deriva a sua entidade, com tabela própria.</summary>
public abstract class VersionDetails
{
    public Guid ResourceId { get; init; }
    public int VersionNumber { get; init; }
}

/// <summary>Título, resumo e conteúdo já normalizados para a busca, em tabela própria para as listagens não os carregarem.</summary>
public sealed class VersionSearchText
{
    public Guid ResourceId { get; init; }
    public int VersionNumber { get; init; }
    public string Text { get; set; } = string.Empty;
}

public sealed class VersionSource
{
    public string Url { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Publisher { get; set; }
    public string? Author { get; set; }
    public DateTimeOffset AccessedAt { get; set; }
    public string? SourceVersion { get; set; }
    public string? License { get; set; }
}

public sealed class VersionContributor
{
    public Guid ResourceId { get; init; }
    public int VersionNumber { get; init; }
    public required Guid UserId { get; init; }
    public bool IsPrimary { get; init; }
}

public sealed class Submission
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid ResourceId { get; init; }
    public required int VersionNumber { get; init; }
    public ResourceVersion? Version { get; init; }
    public required Guid SubmitterUserId { get; init; }
    public required DateTimeOffset SubmittedAt { get; init; }
}

public sealed class ReviewEvent
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid SubmissionId { get; init; }
    public required Guid ReviewerUserId { get; init; }
    public required ReviewDecision Decision { get; init; }
    public string? Comment { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
}

public sealed class AvailabilityEvent
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid ResourceId { get; init; }
    public required Guid ActorUserId { get; init; }
    public required Availability From { get; init; }
    public required Availability To { get; init; }
    public required string Justification { get; init; }
    public string? IncidentReference { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
}

public sealed class Appeal
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid ResourceId { get; init; }
    public CatalogResource? Resource { get; init; }
    public Guid? SubmissionId { get; init; }
    public required AppealTarget Target { get; init; }
    /// <summary>Decisão contestada; cada uma admite uma única apelação.</summary>
    public required Guid ContestedEventId { get; init; }
    public required Guid RequesterUserId { get; init; }
    public required string Justification { get; init; }
    public AppealStatus Status { get; set; }
    public required DateTimeOffset CreatedAt { get; init; }
    public Guid? DecidedByUserId { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? Reason { get; set; }
    public Guid Revision { get; set; } = Guid.NewGuid();
}

/// <summary>Aviso de conteúdo incorreto. Nenhuma resposta identifica quem avisou.</summary>
public sealed class ResourceReport
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid ResourceId { get; init; }
    /// <summary>Versão publicada no momento do aviso.</summary>
    public required int VersionNumber { get; init; }
    public ResourceVersion? Version { get; init; }
    public required Guid ReporterUserId { get; init; }
    public required ReportReason Reason { get; init; }
    public required string Comment { get; init; }
    public ReportStatus Status { get; set; }
    public required DateTimeOffset CreatedAt { get; init; }
    public Guid? ResolvedByUserId { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public string? Note { get; set; }
}
