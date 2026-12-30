using Microsoft.EntityFrameworkCore;
using Testalume.Infrastructure.Api;
using Testalume.Infrastructure.Persistence;
using Testalume.Modules.Catalog.Domain;

namespace Testalume.Modules.Catalog;

/// <summary>Leitura pública: apenas a versão publicada vigente de recurso ativo em categoria publicável.</summary>
public sealed class PublicCatalogService(TestalumeDbContext context, ContentMapper mapper)
{
    public async Task<PageResponse<ResourceListItemResponse>> SearchAsync(
        SearchQuery query, CancellationToken cancellationToken)
    {
        var rows = await WithWordsAsync(Published(), query.Q ?? "", cancellationToken);

        if (query.ModuleKey is { } module)
        {
            rows = rows.Where(x => x.Resource.ModuleKey == module);
        }

        if (query.CategoryId is { } category)
        {
            rows = rows.Where(x => x.Resource.CategoryId == category);
        }

        foreach (var termId in query.TermId)
        {
            rows = rows.Where(x => x.Version.Terms.Any(t => t.Id == termId));
        }

        if (query.Language is { } language)
        {
            rows = rows.Where(x => x.Version.Language == language);
        }

        rows = query.Sort == "titleAsc"
            ? rows.OrderBy(x => x.Version.Title).ThenBy(x => x.Resource.Id)
            : rows.OrderByDescending(x => x.Version.PublishedAt).ThenBy(x => x.Resource.Id);

        var page = await rows.ToPageAsync(query, cancellationToken);
        return new PageResponse<ResourceListItemResponse>(
            page.Items.Select(ToListItem).ToList(), page.Page, page.PageSize, page.HasNext);
    }

    public async Task<ResourceResponse> GetAsync(Guid resourceId, CancellationToken cancellationToken)
    {
        var found = await Published()
            .Where(x => x.Resource.Id == resourceId)
            .Select(x => new { Row = x, x.Version.Details, x.Version.Terms })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw ApiException.NotFound();
        var item = ToListItem(found.Row);
        return new ResourceResponse(
            item.ResourceId, item.ModuleKey, item.Category, item.Version,
            mapper.Details(found.Details!, item.ModuleKey), ContentMapper.Sources(found.Row.Version),
            ContentMapper.Terms(found.Terms));
    }

    private async Task<IQueryable<PublishedRow>> WithWordsAsync(
        IQueryable<PublishedRow> rows, string text, CancellationToken cancellationToken)
    {
        var words = ContentMapper.NormalizeForSearch(text)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();
        if (words.Count == 0)
        {
            return rows;
        }

        var termNames = await context.TaxonomyTerms
            .Where(t => words.Any(word => t.SearchName.Contains(word)))
            .Select(t => t.SearchName)
            .ToListAsync(cancellationToken);
        var inTerms = words.ToLookup(word => termNames.Any(name => name.Contains(word, StringComparison.Ordinal)));

        // LIKE diferencia maiúsculas, mas o texto gravado e as palavras passam pela mesma normalização; ILIKE a refaria a cada linha.
        // A palavra que não está em nenhum termo fica fora do OU abaixo, que impediria o uso do índice.
        foreach (var pattern in inTerms[false].Select(LikePattern))
        {
            rows = rows.Where(x => EF.Functions.Like(x.Version.SearchText!.Text, pattern, "\\"));
        }

        if (!inTerms[true].Any())
        {
            return rows;
        }

        // Os nomes de cada versão são juntados uma vez só: procurar nos termos a cada palavra levaria segundos com muitas palavras.
        var names =
            from version in context.ResourceVersions
            from term in version.Terms
            group term by new { version.ResourceId, version.Number } into terms
            select new { terms.Key, Text = string.Join("\n", terms.Select(t => t.SearchName)) };
        var named = rows.LeftJoin(
            names, x => new { x.Version.ResourceId, x.Version.Number }, n => n.Key, (row, n) => new { Row = row, Names = n!.Text });
        foreach (var pattern in inTerms[true].Select(LikePattern))
        {
            named = named.Where(x => EF.Functions.Like(x.Row.Version.SearchText!.Text, pattern, "\\")
                || EF.Functions.Like(x.Names, pattern, "\\"));
        }

        return named.Select(x => x.Row);
    }

    private static string LikePattern(string word) =>
        $"%{word.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";

    private IQueryable<PublishedRow> Published() =>
        from resource in context.Resources.AsNoTracking()
        join version in context.ResourceVersions.AsNoTracking()
            on new { Id = resource.Id, Number = resource.PublishedVersionNumber }
            equals new { Id = version.ResourceId, Number = (int?)version.Number }
        where resource.Availability == Availability.Active && resource.Category!.IsPublishable
        select new PublishedRow { Resource = resource, Category = resource.Category!, Version = version };

    private static ResourceListItemResponse ToListItem(PublishedRow row) => new(
        row.Resource.Id,
        row.Resource.ModuleKey,
        new CategoryResponse(row.Category.Id, row.Category.Name, row.Category.Slug, row.Category.ParentCategoryId),
        new PublicVersionResponse(
            row.Version.Number, row.Version.Title, row.Version.Slug, row.Version.Summary, row.Version.Language,
            row.Version.PublishedAt!.Value));

    private sealed class PublishedRow
    {
        public required CatalogResource Resource { get; init; }
        public required Category Category { get; init; }
        public required ResourceVersion Version { get; init; }
    }
}
