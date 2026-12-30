"use client";

import { useState } from "react";
import type { components } from "@/lib/api-types";
import { TERM_TYPES } from "@/lib/term-types";

type Term = components["schemas"]["TermSummary"];

const VISIBLE = 20;
const normalize = (value: string) => value.normalize("NFD").replace(/\p{M}/gu, "").toLowerCase();

/**
 * `active` são os termos que podem ser escolhidos; `used`, os já escolhidos, que podem incluir arquivados.
 * `sendNames` envia também o nome de cada escolhido, em `termName`, na ordem de `termId`.
 */
export function TermPicker({ active, used, hint, sendNames = false }: { active: Term[]; used: Term[]; hint: string; sendNames?: boolean }) {
  const activeIds = new Set(active.map((term) => term.termId));
  const archived = used.filter((term) => !activeIds.has(term.termId));

  return (
    <div className="stack">
      <p className="muted">{hint}</p>
      {TERM_TYPES.map(({ type, plural }) => (
        <TermGroup
          key={type}
          legend={plural}
          active={active.filter((term) => term.type === type)}
          archived={archived.filter((term) => term.type === type)}
          used={used}
          sendNames={sendNames}
        />
      ))}
    </div>
  );
}

function TermGroup({
  legend,
  active,
  archived,
  used,
  sendNames,
}: {
  legend: string;
  active: Term[];
  archived: Term[];
  used: Term[];
  sendNames: boolean;
}) {
  const [filter, setFilter] = useState("");
  // Um termo já marcado alguma vez fica na tela, mesmo fora do filtro: fora dela, não seria enviado.
  const [choices, setChoices] = useState(() => new Map(used.map((term) => [term.termId, true])));

  const matches = active.filter((term) => normalize(term.name).includes(normalize(filter.trim())));
  const listed = new Set(matches.slice(0, VISIBLE).map((term) => term.termId));
  const options = [
    ...archived.map((term) => ({ ...term, label: `${term.name} (arquivado)` })),
    ...active.filter((term) => listed.has(term.termId) || choices.has(term.termId)).map((term) => ({ ...term, label: term.name })),
  ];

  return (
    <fieldset className="stack">
      <legend>{legend}</legend>
      {active.length > VISIBLE && (
        <>
          <label>
            Filtrar {legend.toLowerCase()}
            <input
              value={filter}
              onChange={(event) => setFilter(event.target.value)}
              // Sem isto, Enter no filtro salvaria o formulário.
              onKeyDown={(event) => event.key === "Enter" && event.preventDefault()}
            />
          </label>
          <p className="muted" aria-live="polite">
            {matches.length > VISIBLE
              ? `Mostrando ${VISIBLE} de ${matches.length}. Use o filtro para achar os demais.`
              : `Encontrados: ${matches.length}.`}
          </p>
        </>
      )}
      {options.length === 0 && active.length === 0 && <p className="muted">Nenhum termo cadastrado.</p>}
      <div className="flex flex-wrap gap-x-6 gap-y-2">
        {options.map((term) => (
          <label key={term.termId} className="check">
            <input
              type="checkbox"
              name="termId"
              value={term.termId}
              checked={choices.get(term.termId) ?? false}
              onChange={(event) => setChoices(new Map(choices).set(term.termId, event.target.checked))}
            />
            {term.label}
            {sendNames && choices.get(term.termId) && <input type="hidden" name="termName" value={term.name} />}
          </label>
        ))}
      </div>
    </fieldset>
  );
}
