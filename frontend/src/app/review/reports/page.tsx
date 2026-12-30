import Link from "next/link";
import { ActionForm } from "@/components/action-form";
import { resolveReport } from "@/lib/actions";
import { load, type Schemas } from "@/lib/api";
import { REPORT_REASONS } from "@/lib/report-reasons";

export const metadata = { title: "Avisos de conteúdo" };

export default async function ReportsPage({ searchParams }: PageProps<"/review/reports">) {
  const params = await searchParams;
  const page = Math.max(1, Number(params.page) || 1);
  const { data } = await load<Schemas["ReportPage"]>(`/api/v1/moderation/reports?page=${page}`);

  return (
    <>
      <h1>Avisos de conteúdo</h1>
      {params.resolved && <p role="status" className="notice">Aviso encerrado.</p>}
      <p className="muted">
        Encerrar um aviso não altera o conteúdo. Se o link disser “Não encontrado”, o conteúdo saiu do ar depois do
        aviso, que ainda pode ser encerrado.
      </p>
      {data.items.length === 0 && <p className="muted">Nenhum aviso aberto.</p>}
      <ul className="stack !list-none !pl-0">
        {data.items.map((item) => (
          <li key={item.reportId} className="card stack">
            <h2><Link href={`/resources/${item.resourceId}`}>{item.title}</Link></h2>
            <p className="muted">
              {REPORT_REASONS[item.reason]} · avisado em {new Date(item.createdAt).toLocaleString("pt-BR")} · versão
              avisada: {item.versionNumber} · última versão publicada: {item.publishedVersionNumber}
            </p>
            <p className="whitespace-pre-line">{item.comment}</p>
            <ActionForm action={resolveReport} submit="Encerrar aviso">
              <input type="hidden" name="reportId" value={item.reportId} />
              <label>
                Resultado
                <select name="resolution">
                  <option value="Resolved">Resolvido</option>
                  <option value="Dismissed">Descartar</option>
                </select>
              </label>
              <label>
                Nota (opcional)
                <textarea name="note" maxLength={2000} />
              </label>
            </ActionForm>
          </li>
        ))}
      </ul>
      <nav aria-label="Paginação" className="flex gap-4">
        {page > 1 && <Link href={{ query: { page: page - 1 } }}>Anterior</Link>}
        {data.hasNext && <Link href={{ query: { page: page + 1 } }}>Próxima</Link>}
      </nav>
    </>
  );
}
