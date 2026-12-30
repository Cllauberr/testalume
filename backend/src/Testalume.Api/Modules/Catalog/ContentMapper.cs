using System.Globalization;
using System.Text;
using Testalume.Modules.Catalog.Domain;

namespace Testalume.Modules.Catalog;

public sealed class ContentMapper(IEnumerable<ContentModule> modules)
{
    /// <summary>
    /// Não altera os termos, que dependem do banco. Em versão já gravada, exige <see cref="ResourceVersion.Details"/>
    /// e <see cref="ResourceVersion.SearchText"/> carregados.
    /// </summary>
    public void Apply(ResourceVersion version, string moduleKey, VersionContentDto content, DateTimeOffset now)
    {
        version.Title = content.Title.Trim();
        version.Slug = Slugify(version.Title);
        version.Summary = content.Summary;
        version.Language = content.Language;
        version.Origin = content.Origin;
        version.AiAssisted = content.AiAssisted;
        version.ChangeSummary = content.ChangeSummary;
        var module = Module(moduleKey);
        version.Details = module.Write(content.Details, version.Details);
        version.SearchText ??= new VersionSearchText();
        version.SearchText.Text = NormalizeForSearch(string.Join('\n',
            new[] { version.Title, version.Summary }.OfType<string>().Concat(module.SearchableTexts(version.Details))));
        version.Sources = content.Sources
            .Select(s => new VersionSource
            {
                Url = s.Url,
                Title = s.Title,
                Publisher = s.Publisher,
                Author = s.Author,
                AccessedAt = s.AccessedAt.ToUniversalTime(),
                SourceVersion = s.SourceVersion,
                License = s.License
            })
            .ToList();
        version.UpdatedAt = now;
        version.Revision = Guid.NewGuid();
    }

    /// <summary>Exige <see cref="ResourceVersion.Details"/> e <see cref="ResourceVersion.Terms"/> carregados.</summary>
    public VersionContentDto Content(ResourceVersion version, string moduleKey) => new()
    {
        Title = version.Title,
        Summary = version.Summary,
        Language = version.Language,
        ChangeSummary = version.ChangeSummary,
        Origin = version.Origin,
        AiAssisted = version.AiAssisted,
        Details = Details(version.Details!, moduleKey),
        Sources = Sources(version),
        TermIds = Terms(version.Terms).Select(t => t.TermId).ToList()
    };

    public VersionDetailsDto Details(VersionDetails details, string moduleKey) => Module(moduleKey).Read(details);

    public static List<SourceDto> Sources(ResourceVersion version) => version.Sources
        .Select(s => new SourceDto
        {
            Url = s.Url,
            Title = s.Title,
            Publisher = s.Publisher,
            Author = s.Author,
            AccessedAt = s.AccessedAt,
            SourceVersion = s.SourceVersion,
            License = s.License
        })
        .ToList();

    public static List<TermResponse> Terms(IEnumerable<TaxonomyTerm> terms) => terms
        .OrderBy(t => t.Name, StringComparer.InvariantCultureIgnoreCase).ThenBy(t => t.Id)
        .Select(t => new TermResponse(t.Id, t.Type, t.Name, t.Slug))
        .ToList();

    public static string Slugify(string title)
    {
        var builder = new StringBuilder();
        foreach (var character in title.Normalize(NormalizationForm.FormD).ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                builder.Append(character);
            }
            else if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark
                     && builder.Length > 0 && builder[^1] != '-')
            {
                builder.Append('-');
            }
        }

        var slug = builder.ToString().Trim('-');
        return slug.Length == 0 ? "item" : slug;
    }

    /// <summary>Sem acentos e em minúsculas. A migration que preencheu os textos antigos repete esta regra em SQL.</summary>
    public static string NormalizeForSearch(string text)
    {
        // U+FFFE não é um caractere, e Normalize lança exceção ao encontrá-lo.
        var decomposed = text.Replace("\uFFFE", "").Normalize(NormalizationForm.FormD);
        return string.Concat(decomposed.Where(c => c is < '\u0300' or > '\u036F')).ToLowerInvariant();
    }

    private ContentModule Module(string key) => modules.Single(m => m.Key == key);
}
