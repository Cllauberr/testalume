import Link from "next/link";
import { TermPicker } from "@/components/term-picker";
import { isId, load, loadActiveTerms, type Schemas } from "@/lib/api";
import { MAX_FILTER_TERMS } from "@/lib/term-types";

/** Cada link "Remover" repete os outros termos: sem teto, a página cresceria ao quadrado. */
const MAX_LISTED_TERMS = 10;

export default async function Home({ searchParams }: PageProps<"/">) {
  const params = await searchParams;
  const q = typeof params.q === "string" ? params.q.slice(0, 100) : "";
  const page = Math.max(1, Number(params.page) || 1);
  const requested = [params.termId ?? []].flat();
  const termIds = [...new Set(requested.filter(isId).map((termId) => termId.toLowerCase()))];
  const tooMany = termIds.length > MAX_FILTER_TERMS;
  const listedIds = termIds.length > MAX_LISTED_TERMS ? [] : termIds;

  const query = new URLSearchParams({ page: String(page), ...(q && { q }) });
  for (const termId of termIds) query.append("termId", termId);
  const [activeTerms, data] = await Promise.all([
    loadActiveTerms(),
    tooMany ? null : load<Schemas["ResourcePage"]>(`/api/v1/resources?${query}`, { anonymous: true }).then((result) => result.data),
  ]);

  // A lista pública não traz termos arquivados: eles continuam filtrando, mas sem nome.
  const known = activeTerms.filter((term) => listedIds.includes(term.termId));
  const unnamed = listedIds.filter((termId) => !known.some((term) => term.termId === termId));
  const filters = [...known, ...unnamed.map((termId) => ({ termId, name: "Termo arquivado ou desconhecido" }))];
  const href = (selected: string[], number?: number) => ({
    pathname: "/",
    query: { ...(q && { q }), termId: selected, ...(number && { page: number }) },
  });

  return (
    <>
      <h1>Biblioteca de casos de teste</h1>
      {params.forbidden && <p role="alert" className="alert">Você não tem acesso a essa página.</p>}
      {params.removed && <p role="status" className="notice">Recurso retirado de circulação.</p>}
      {/* A chave refaz os campos quando a navegação muda a URL sem recarregar a página. */}
      <form key={query.toString()} role="search" className="stack">
        <div className="row">
          <label>
            Pesquisar
            <input type="search" name="q" defaultValue={q} maxLength={100} aria-describedby="ajuda-busca" />
          </label>
          <button type="submit" className="button">Buscar</button>
        </div>
        <p id="ajuda-busca" className="muted">
          Procura no título, no resumo, no conteúdo e no nome das tags, tecnologias e fornecedores. O caso precisa ter todas as palavras.
        </p>
        {activeTerms.length > 0 && (
          <details>
            <summary className="cursor-pointer">Filtrar por tags, tecnologias e fornecedores</summary>
            <TermPicker
              active={activeTerms}
              used={known}
              hint={`Escolha até ${MAX_FILTER_TERMS} termos, somando tags, tecnologias e fornecedores, e use Buscar. O caso precisa ter todos.`}
            />
          </details>
        )}
        {unnamed.map((termId) => <input key={termId} type="hidden" name="termId" value={termId} />)}
      </form>
      {filters.length > 0 && (
        <section aria-labelledby="filtros">
          <h2 id="filtros">Filtros ativos</h2>
          <ul>
            {filters.map(({ termId, name }) => (
              <li key={termId}>
                {name}{" "}
                <Link href={href(termIds.filter((other) => other !== termId))} aria-label={`Remover o filtro ${name}`}>Remover</Link>
              </li>
            ))}
          </ul>
        </section>
      )}
      {!requested.every(isId) && (
        <p role="alert" className="alert">O endereço tem um filtro inválido, que foi ignorado.</p>
      )}
      {!data ? (
        <p role="alert" className="alert">
          O filtro aceita até {MAX_FILTER_TERMS} termos e há {termIds.length}.{" "}
          {filters.length > 0 ? (
            "Remova alguns para ver os casos."
          ) : (
            <><Link href="/">Limpar busca e filtros</Link>. Usar Buscar também descarta esses filtros.</>
          )}
        </p>
      ) : data.items.length === 0 ? (
        q || termIds.length > 0 ? (
          <p className="muted">
            Nenhum caso publicado atende à busca e aos filtros. <Link href="/">Limpar busca e filtros</Link>
          </p>
        ) : (
          <p className="muted">Nenhum caso publicado encontrado.</p>
        )
      ) : (
        <ul className="stack !list-none !pl-0">
          {data.items.map((item) => (
            <li key={item.resourceId} className="card">
              <h2><Link href={`/resources/${item.resourceId}`}>{item.version.title}</Link></h2>
              <p className="muted">{item.category.name} · {item.version.language}</p>
              {item.version.summary && <p>{item.version.summary}</p>}
            </li>
          ))}
        </ul>
      )}
      <nav aria-label="Paginação" className="flex gap-4">
        {data && page > 1 && <Link href={href(termIds, page - 1)}>Anterior</Link>}
        {data?.hasNext && <Link href={href(termIds, page + 1)}>Próxima</Link>}
      </nav>
    </>
  );
}
