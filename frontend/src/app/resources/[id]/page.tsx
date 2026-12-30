import Link from "next/link";
import { ActionForm } from "@/components/action-form";
import { ContentView } from "@/components/content-view";
import { changeAvailability, reportResource } from "@/lib/actions";
import { getMe, hasRole, id, load, type Schemas } from "@/lib/api";
import { REPORT_REASONS } from "@/lib/report-reasons";

export default async function ResourcePage({ params }: PageProps<"/resources/[id]">) {
  const resourceId = id((await params).id);
  const [{ data }, me] = await Promise.all([
    load<Schemas["ResourceResponse"]>(`/api/v1/resources/${resourceId}`, { anonymous: true }),
    getMe(),
  ]);

  return (
    <article className="stack">
      <h1>{data.version.title}</h1>
      <p className="muted">
        {data.category.name} · versão {data.version.number} · publicada em{" "}
        {new Date(data.version.updatedAt).toLocaleDateString("pt-BR")}
      </p>
      {data.version.summary && <p>{data.version.summary}</p>}
      <ContentView details={data.details} sources={data.sources} terms={data.terms} linkTerms />

      <section className="card stack">
        <h2>Encontrou um erro neste conteúdo?</h2>
        {me ? (
          <ActionForm action={reportResource} submit="Enviar aviso">
            <input type="hidden" name="resourceId" value={resourceId} />
            <label>
              Motivo do aviso
              <select name="reason">
                {Object.entries(REPORT_REASONS).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
              </select>
            </label>
            <label>
              O que está errado
              <textarea name="comment" required maxLength={1000} aria-describedby="ajuda-aviso" />
            </label>
            <p id="ajuda-aviso" className="muted">
              Não inclua dados pessoais, seus ou de outras pessoas. A equipe de revisão lê o aviso, mas não vê quem o enviou.
            </p>
          </ActionForm>
        ) : (
          <p><Link href="/login">Entre</Link> ou <Link href="/register">crie uma conta</Link> para avisar a equipe de revisão.</p>
        )}
      </section>

      {hasRole(me, "EditorialAdmin") && (
        <section className="card">
          <h2>Arquivar</h2>
          <ActionForm action={changeAvailability} submit="Retirar de circulação" variant="button danger">
            <input type="hidden" name="resourceId" value={resourceId} />
            <input type="hidden" name="operation" value="archive" />
            <label>
              Justificativa
              <textarea name="justification" required maxLength={2000} />
            </label>
          </ActionForm>
        </section>
      )}
      {hasRole(me, "PlatformAdmin") && (
        <section className="card">
          <h2>Bloqueio emergencial</h2>
          <ActionForm action={changeAvailability} submit="Bloquear" variant="button danger">
            <input type="hidden" name="resourceId" value={resourceId} />
            <input type="hidden" name="operation" value="block" />
            <label>
              Referência do incidente
              <input name="incidentReference" required maxLength={100} />
            </label>
            <label>
              Justificativa
              <textarea name="justification" required maxLength={2000} />
            </label>
          </ActionForm>
        </section>
      )}
    </article>
  );
}
