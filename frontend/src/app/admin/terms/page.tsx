import { ActionForm } from "@/components/action-form";
import { saveTerm } from "@/lib/actions";
import { loadAll, type Schemas } from "@/lib/api";

export const metadata = { title: "Tags e tecnologias" };

type Term = Schemas["TermAdminResponse"];

const TYPES: { type: Schemas["TermType"]; label: string; plural: string }[] = [
  { type: "Tag", label: "Tag", plural: "Tags" },
  { type: "Technology", label: "Tecnologia", plural: "Tecnologias" },
];

export default async function TermsPage() {
  const terms = await loadAll<Term>("/api/v1/terms?includeArchived=true");

  return (
    <>
      <h1>Tags e tecnologias</h1>
      <p>
        Renomear um termo vale na hora em todo conteúdo que o usa, inclusive o já publicado. Um termo arquivado não
        pode ser escolhido em novos conteúdos, mas o slug dele continua ocupado.
      </p>
      <section className="card">
        <h2>Novo termo</h2>
        <TermForm />
      </section>
      {TYPES.map(({ type, plural }) => {
        const items = terms.filter((term) => term.type === type);
        return (
          <section key={type} aria-labelledby={type} className="stack">
            <h2 id={type}>{plural}</h2>
            {items.length === 0 ? (
              <p className="muted">Nenhum termo cadastrado.</p>
            ) : (
              <ul className="stack !list-none !pl-0">
                {items.map((term) => (
                  <li key={term.termId} className="card">
                    <h3 className="font-semibold">{term.name}{!term.isActive && " (arquivado)"}</h3>
                    <TermForm term={term} />
                  </li>
                ))}
              </ul>
            )}
          </section>
        );
      })}
    </>
  );
}

function TermForm({ term }: { term?: Term }) {
  return (
    <ActionForm action={saveTerm} submit={term ? "Salvar" : "Criar termo"}>
      {/* Salvar um termo atualiza a página inteira: a chave impede que um ETag novo acompanhe campos antigos. */}
      <div key={term?.etag} className="stack">
        <input type="hidden" name="termId" value={term?.termId ?? ""} />
        <input type="hidden" name="etag" value={term?.etag ?? ""} />
        <div className="row">
          {!term && (
            <label>
              Tipo (não muda depois)
              <select name="type">
                {TYPES.map(({ type, label }) => <option key={type} value={type}>{label}</option>)}
              </select>
            </label>
          )}
          <label>
            Nome
            <input name="name" required maxLength={100} defaultValue={term?.name} />
          </label>
          <label>
            Slug
            <input name="slug" required maxLength={100} pattern="[a-z0-9]+(-[a-z0-9]+)*" defaultValue={term?.slug} />
          </label>
        </div>
        {term && (
          <label className="check">
            <input type="checkbox" name="isActive" defaultChecked={term.isActive} />
            Ativo (desmarque para arquivar)
          </label>
        )}
      </div>
    </ActionForm>
  );
}
