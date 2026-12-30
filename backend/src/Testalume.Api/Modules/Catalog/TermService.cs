using Microsoft.EntityFrameworkCore;
using Testalume.Infrastructure.Api;
using Testalume.Infrastructure.Persistence;
using Testalume.Modules.Authorization;
using Testalume.Modules.Authorization.Domain;
using Testalume.Modules.Catalog.Domain;

namespace Testalume.Modules.Catalog;

public sealed class TermService(TestalumeDbContext context, IAccessService access)
{
    public async Task<PageResponse<object>> ListAsync(TermQuery query, Actor? actor, CancellationToken cancellationToken)
    {
        if (query.IncludeArchived)
        {
            await EnsureManagerAsync(actor ?? throw ApiException.Unauthorized(), cancellationToken);
        }

        var page = await context.TaxonomyTerms.AsNoTracking()
            .Where(t => (query.IncludeArchived || t.IsActive) && (query.Type == null || t.Type == query.Type))
            .OrderBy(t => t.Name).ThenBy(t => t.Id)
            .ToPageAsync(query, cancellationToken);

        var items = page.Items
            .Select(t => query.IncludeArchived
                ? (object)ToAdminResponse(t)
                : new TermResponse(t.Id, t.Type, t.Name, t.Slug))
            .ToList();
        return new PageResponse<object>(items, page.Page, page.PageSize, page.HasNext);
    }

    public async Task<TermAdminResponse> CreateAsync(
        CreateTermRequest request, Actor actor, CancellationToken cancellationToken)
    {
        await EnsureManagerAsync(actor, cancellationToken);
        var name = request.Name.Trim();
        var term = new TaxonomyTerm
        {
            Type = request.Type,
            Name = name,
            SearchName = ContentMapper.NormalizeForSearch(name),
            Slug = request.Slug
        };
        context.TaxonomyTerms.Add(term);
        await context.SaveChangesAsync(cancellationToken);
        return ToAdminResponse(term);
    }

    public async Task<TermAdminResponse> UpdateAsync(
        Guid termId, UpdateTermRequest request, string? ifMatch, Actor actor, CancellationToken cancellationToken)
    {
        await EnsureManagerAsync(actor, cancellationToken);
        var term = await context.TaxonomyTerms.SingleOrDefaultAsync(t => t.Id == termId, cancellationToken)
            ?? throw ApiException.NotFound();
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            throw ApiException.MissingIfMatch();
        }

        if (ifMatch != ETag(term))
        {
            throw Stale();
        }

        term.Name = request.Name.Trim();
        term.SearchName = ContentMapper.NormalizeForSearch(term.Name);
        term.Slug = request.Slug;
        term.IsActive = request.IsActive;
        term.Revision = Guid.NewGuid();
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw Stale();
        }

        return ToAdminResponse(term);
    }

    private static TermAdminResponse ToAdminResponse(TaxonomyTerm t) =>
        new(t.Id, t.Type, t.Name, t.Slug, t.IsActive, ETag(t));

    private static string ETag(TaxonomyTerm term) => $"\"{term.Revision:N}\"";

    private static ApiException Stale() => ApiException.Stale("The term changed. Reload it and try again.");

    // O vocabulário é da plataforma toda: basta administrar a taxonomia de algum módulo.
    private async Task EnsureManagerAsync(Actor actor, CancellationToken cancellationToken)
    {
        if (!(await access.ScopeAsync(actor, Permissions.TaxonomyManage, cancellationToken)).Any)
        {
            throw ApiException.Forbidden();
        }
    }
}
