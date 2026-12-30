import Link from "next/link";
import type { Schemas } from "@/lib/api";
import { TERM_TYPES } from "@/lib/term-types";

/** `linkTerms` leva cada termo ao catálogo filtrado; sem ele, são só texto, para não tirar ninguém de um formulário. */
export function ContentView({
  details,
  sources,
  terms,
  linkTerms = false,
}: {
  details: Schemas["TestCaseDetails"];
  sources?: Schemas["Source"][];
  terms: Schemas["TermSummary"][];
  linkTerms?: boolean;
}) {
  return (
    <div className="stack">
      <p className="muted">Prioridade {details.priority}</p>
      {TERM_TYPES.map(({ type, plural }) => {
        const items = terms.filter((term) => term.type === type);
        return items.length > 0 && (
          <section key={type} aria-labelledby={type}>
            <h2 id={type}>{plural}</h2>
            <ul>
              {items.map((term) => (
                <li key={term.termId}>
                  {linkTerms ? <Link href={`/?termId=${term.termId}`}>{term.name}</Link> : term.name}
                </li>
              ))}
            </ul>
          </section>
        );
      })}
      {details.preconditions.length > 0 && (
        <section>
          <h2>Pré-condições</h2>
          <ul>{details.preconditions.map((item, index) => <li key={index}>{item}</li>)}</ul>
        </section>
      )}
      <section>
        <h2>Passos</h2>
        <ol>
          {details.steps.map((step) => (
            <li key={step.order}>
              <p>{step.action}</p>
              <p className="muted">Esperado: {step.expectedResult}</p>
            </li>
          ))}
        </ol>
      </section>
      {!!sources?.length && (
        <section>
          <h2>Fontes</h2>
          <ul>
            {sources.map((source) => (
              <li key={source.url}>
                {/* A API só aceita http e https. */}
                <a href={source.url} rel="noreferrer noopener" target="_blank">{source.title}</a>
                {source.license && <span className="muted"> — {source.license}</span>}
              </li>
            ))}
          </ul>
        </section>
      )}
    </div>
  );
}
