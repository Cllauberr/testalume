using Testalume.Infrastructure.Api;
using Testalume.Modules.Catalog.Domain;

namespace Testalume.Modules.Catalog;

/// <summary>O que o núcleo precisa saber de um módulo de conteúdo.</summary>
public abstract class ContentModule(string key, string kind, Type detailsType)
{
    /// <summary>Valor de <c>moduleKey</c>.</summary>
    public string Key { get; } = key;

    /// <summary>Valor de <c>details.kind</c>.</summary>
    public string Kind { get; } = kind;

    public Type DetailsType { get; } = detailsType;

    /// <summary>Grava o conteúdo recebido nos detalhes atuais ou, sem eles, em novos.</summary>
    public abstract VersionDetails Write(VersionDetailsDto content, VersionDetails? current);

    public abstract VersionDetailsDto Read(VersionDetails details);

    /// <summary>Textos dos detalhes que a busca pública deve achar, como o usuário os lê.</summary>
    public abstract IEnumerable<string> SearchableTexts(VersionDetails details);
}

/// <summary>Base de um módulo: liga a entidade <typeparamref name="TDetails"/> ao formato HTTP <typeparamref name="TDto"/>.</summary>
public abstract class ContentModule<TDetails, TDto>(string key, string kind) : ContentModule(key, kind, typeof(TDto))
    where TDetails : VersionDetails, new()
    where TDto : VersionDetailsDto
{
    public sealed override VersionDetails Write(VersionDetailsDto content, VersionDetails? current)
    {
        if (content is not TDto typed)
        {
            throw ApiException.Invalid($"The details of this module must have the kind {Kind}.");
        }

        var details = (TDetails?)current ?? new TDetails();
        Apply(typed, details);
        return details;
    }

    public sealed override VersionDetailsDto Read(VersionDetails details) => ToDto((TDetails)details);

    public sealed override IEnumerable<string> SearchableTexts(VersionDetails details) => SearchableTexts((TDetails)details);

    protected abstract void Apply(TDto content, TDetails details);

    protected abstract TDto ToDto(TDetails details);

    protected abstract IEnumerable<string> SearchableTexts(TDetails details);
}
