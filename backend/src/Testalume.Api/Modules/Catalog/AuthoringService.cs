using Microsoft.EntityFrameworkCore;
using Testalume.Infrastructure.Api;
using Testalume.Infrastructure.Persistence;
using Testalume.Modules.Authorization;
using Testalume.Modules.Authorization.Domain;
using Testalume.Modules.Catalog.Domain;

namespace Testalume.Modules.Catalog;

public sealed record VersionResult(VersionResponse Body, string ETag);

/// <summary>Rascunhos, submissões e contribuições do autor.</summary>
public sealed class AuthoringService(
    TestalumeDbContext context, IAccessService access, ContentMapper mapper, TimeProvider time)
{
    public async Task<VersionResult> CreateResourceAsync(
        CreateResourceRequest request, Actor actor, CancellationToken cancellationToken)
    {
        await RequireAsync(actor, Permissions.ResourceCreate, request.ModuleKey, cancellationToken);
        if (!await context.Categories.AnyAsync(
            c => c.Id == request.CategoryId && c.ModuleKey == request.ModuleKey && c.IsPublishable, cancellationToken))
        {
            throw ApiException.Invalid("The category is not available in this module.");
        }

        var resource = new CatalogResource
        {
            ModuleKey = request.ModuleKey,
            CategoryId = request.CategoryId,
            CreatedAt = time.GetUtcNow()
        };
        context.Resources.Add(resource);
        return await AddDraftAsync(resource, 1, request.InitialVersion, actor, cancellationToken);
    }

    public async Task<VersionResult> CreateVersionAsync(
        Guid resourceId, VersionContentDto content, Actor actor, CancellationToken cancellationToken)
    {
        var resource = await context.Resources.AsNoTracking().Include(r => r.Category)
            .SingleOrDefaultAsync(r => r.Id == resourceId, cancellationToken)
            ?? throw ApiException.NotFound();
        if (!await context.VersionContributors.AnyAsync(
            c => c.ResourceId == resourceId && c.UserId == actor.Id, cancellationToken))
        {
            throw resource.IsPublic() ? ApiException.Forbidden() : ApiException.NotFound();
        }

        await RequireAsync(actor, Permissions.ResourceCreate, resource.ModuleKey, cancellationToken);
        if (resource.Availability != Availability.Active)
        {
            throw ApiException.Conflict("The resource is not active.");
        }

        var versions = context.ResourceVersions.Where(v => v.ResourceId == resourceId);
        if (await versions.AnyAsync(
            v => v.Status == VersionStatus.Draft || v.Status == VersionStatus.InReview, cancellationToken))
        {
            throw ApiException.Conflict("This resource already has an open version.", "open_version_exists");
        }

        var number = await versions.MaxAsync(v => v.Number, cancellationToken) + 1;
        return await AddDraftAsync(resource, number, content, actor, cancellationToken);
    }

    public async Task<VersionResult> GetVersionAsync(
        Guid resourceId, int number, Actor actor, CancellationToken cancellationToken)
    {
        var (version, _) = await FindVisibleAsync(resourceId, number, actor, cancellationToken);
        return await ToResultAsync(version, version.Resource!.ModuleKey, cancellationToken);
    }

    public async Task<VersionResult> UpdateDraftAsync(
        Guid resourceId, int number, VersionContentDto content, string? ifMatch, Actor actor,
        CancellationToken cancellationToken)
    {
        var version = await FindOwnDraftAsync(
            resourceId, number, ifMatch, actor, Permissions.ResourceEditOwn, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        mapper.Apply(version, version.Resource!.ModuleKey, content, time.GetUtcNow());
        // A versão vai antes dos termos: a Revision recusa a edição atrasada, que senão repetiria um termo já gravado.
        await SaveDraftAsync(cancellationToken);
        await SaveTermsAsync(version, content.TermIds, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await ToResultAsync(version, version.Resource.ModuleKey, cancellationToken);
    }

    public async Task<SubmissionResponse> SubmitAsync(
        Guid resourceId, int number, string? ifMatch, Actor actor, CancellationToken cancellationToken)
    {
        var version = await FindOwnDraftAsync(
            resourceId, number, ifMatch, actor, Permissions.ResourceSubmit, cancellationToken);
        if (version.Origin == ContentOrigin.External && version.Sources.Count == 0)
        {
            throw ApiException.Invalid("External content needs at least one source before submission.");
        }

        if (version.Resource!.Availability != Availability.Active)
        {
            throw ApiException.Conflict("The resource is not active.");
        }

        var now = time.GetUtcNow();
        version.Status = VersionStatus.InReview;
        version.UpdatedAt = now;
        version.Revision = Guid.NewGuid();
        var submission = new Submission
        {
            ResourceId = resourceId,
            VersionNumber = number,
            SubmitterUserId = actor.Id,
            SubmittedAt = now
        };
        context.Submissions.Add(submission);
        await SaveDraftAsync(cancellationToken);
        return new SubmissionResponse(submission.Id, resourceId, number, version.Status, now);
    }

    public async Task<PageResponse<ContributionItemResponse>> ListContributionsAsync(
        ContributionQuery query, Actor actor, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(actor, Permissions.ResourceReadDraft, cancellationToken);
        var modules = scope.Modules.ToList();
        var versions = context.ResourceVersions.AsNoTracking()
            .Where(v => v.Contributors.Any(c => c.UserId == actor.Id))
            .Where(v => scope.Global || modules.Contains(v.Resource!.ModuleKey));
        if (query.VersionStatus is { } status)
        {
            versions = versions.Where(v => v.Status == status);
        }

        return await versions
            .OrderByDescending(v => v.UpdatedAt).ThenBy(v => v.ResourceId).ThenByDescending(v => v.Number)
            .Select(v => new ContributionItemResponse(
                v.ResourceId,
                v.Number,
                v.Title,
                v.Status,
                v.Resource!.Availability,
                context.Submissions
                    .Where(s => s.ResourceId == v.ResourceId && s.VersionNumber == v.Number)
                    .Select(s => (Guid?)s.Id)
                    .FirstOrDefault(),
                context.Appeals
                    .Where(a => a.ResourceId == v.ResourceId
                        && (context.Submissions.Any(s => s.Id == a.SubmissionId && s.VersionNumber == v.Number)
                            || (a.Target == AppealTarget.Archival && v.Resource.PublishedVersionNumber == v.Number)))
                    .OrderByDescending(a => a.CreatedAt)
                    .Select(a => (AppealStatus?)a.Status)
                    .FirstOrDefault()))
            .ToPageAsync(query, cancellationToken);
    }

    public static string ETag(ResourceVersion version) => $"\"{version.Revision:N}\"";

    private async Task<VersionResult> AddDraftAsync(
        CatalogResource resource, int number, VersionContentDto content, Actor actor, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var version = new ResourceVersion { ResourceId = resource.Id, Number = number, CreatedAt = now };
        mapper.Apply(version, resource.ModuleKey, content, now);
        version.Contributors.Add(new VersionContributor
        {
            ResourceId = resource.Id,
            VersionNumber = number,
            UserId = actor.Id,
            IsPrimary = true
        });
        context.ResourceVersions.Add(version);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        await SaveTermsAsync(version, content.TermIds, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await ToResultAsync(version, resource.ModuleKey, cancellationToken);
    }

    private async Task SaveTermsAsync(
        ResourceVersion version, IReadOnlyList<Guid> termIds, CancellationToken cancellationToken)
    {
        // A trava, até o fim da transação, impede que um termo seja arquivado entre esta leitura e a gravação.
        var terms = await context.TaxonomyTerms
            .FromSql($"""SELECT * FROM "TaxonomyTerms" WHERE "Id" = ANY({termIds.ToArray()}) FOR SHARE""")
            .ToListAsync(cancellationToken);
        if (terms.Count != termIds.Count)
        {
            throw ApiException.Invalid("A term does not exist.");
        }

        var archived = terms.Where(t => !t.IsActive).Select(t => t.Id).ToList();
        if (archived.Count > 0)
        {
            var inUse = await context.ResourceVersions
                .Where(v => v.ResourceId == version.ResourceId)
                .SelectMany(v => v.Terms)
                .Where(t => archived.Contains(t.Id))
                .Select(t => t.Id).Distinct()
                .CountAsync(cancellationToken);
            if (inUse != archived.Count)
            {
                throw ApiException.Invalid("An archived term can only be kept where the resource already uses it.");
            }
        }

        version.Terms = terms;
        await context.SaveChangesAsync(cancellationToken);
    }

    private async Task<(ResourceVersion Version, bool IsContributor)> FindVisibleAsync(
        Guid resourceId, int number, Actor actor, CancellationToken cancellationToken)
    {
        var version = await context.ResourceVersions
            .Include(v => v.Resource)
            .Include(v => v.Details)
            .Include(v => v.SearchText)
            .Include(v => v.Contributors)
            .Include(v => v.Terms)
            .AsSplitQuery()
            .SingleOrDefaultAsync(v => v.ResourceId == resourceId && v.Number == number, cancellationToken)
            ?? throw ApiException.NotFound();
        var module = version.Resource!.ModuleKey;
        var isContributor = version.Contributors.Any(c => c.UserId == actor.Id);

        var visible = isContributor
            && (await access.ScopeAsync(actor, Permissions.ResourceReadDraft, cancellationToken)).Allows(module);
        visible = visible || (version.Status != VersionStatus.Draft
            && (await access.ScopeAsync(actor, Permissions.ReviewQueueRead, cancellationToken)).Allows(module));

        return visible ? (version, isContributor) : throw ApiException.NotFound();
    }

    private async Task<ResourceVersion> FindOwnDraftAsync(
        Guid resourceId, int number, string? ifMatch, Actor actor, string permission,
        CancellationToken cancellationToken)
    {
        var (version, isContributor) = await FindVisibleAsync(resourceId, number, actor, cancellationToken);
        if (!isContributor)
        {
            throw ApiException.Forbidden();
        }

        await RequireAsync(actor, permission, version.Resource!.ModuleKey, cancellationToken);
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            throw ApiException.MissingIfMatch();
        }

        if (version.Status != VersionStatus.Draft)
        {
            throw ApiException.Conflict("Only drafts can be changed or submitted.");
        }

        return ifMatch == ETag(version) ? version : throw Stale();
    }

    private async Task SaveDraftAsync(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw Stale();
        }
    }

    private static ApiException Stale() =>
        ApiException.Stale("The draft changed. Reload it and try again.");

    private async Task RequireAsync(Actor actor, string permission, string module, CancellationToken cancellationToken)
    {
        if (!(await access.ScopeAsync(actor, permission, cancellationToken)).Allows(module))
        {
            throw ApiException.Forbidden();
        }
    }

    private async Task<VersionResult> ToResultAsync(
        ResourceVersion version, string moduleKey, CancellationToken cancellationToken)
    {
        var feedback = await (
                from review in context.ReviewEvents.AsNoTracking()
                join submission in context.Submissions on review.SubmissionId equals submission.Id
                where submission.ResourceId == version.ResourceId && submission.VersionNumber == version.Number
                orderby review.CreatedAt
                select new ReviewFeedbackResponse(review.Decision, review.Comment, review.CreatedAt))
            .ToListAsync(cancellationToken);
        var body = new VersionResponse(
            version.ResourceId, version.Number, version.Status, mapper.Content(version, moduleKey),
            ContentMapper.Terms(version.Terms), version.UpdatedAt, feedback);
        return new VersionResult(body, ETag(version));
    }
}

internal static class ResourceRules
{
    /// <summary>Exige <see cref="CatalogResource.Category"/> carregada.</summary>
    public static bool IsPublic(this CatalogResource resource) =>
        resource.Availability == Availability.Active
        && resource.PublishedVersionNumber is not null
        && resource.Category!.IsPublishable;

    public static void EnsureNotSuperseded(this CatalogResource resource, int versionNumber)
    {
        if (resource.PublishedVersionNumber > versionNumber)
        {
            throw ApiException.Conflict("A newer version is already published.", "newer_version_published");
        }
    }
}
