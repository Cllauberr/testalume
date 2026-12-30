import type { components } from "./api-types";

/** Limite da API para os termos de uma versão. */
export const MAX_TERMS = 20;
/** Limite da API para os termos do filtro do catálogo. */
export const MAX_FILTER_TERMS = 5;

export const TERM_TYPES: { type: components["schemas"]["TermType"]; label: string; plural: string }[] = [
  { type: "Tag", label: "Tag", plural: "Tags" },
  { type: "Technology", label: "Tecnologia", plural: "Tecnologias" },
  { type: "Vendor", label: "Fornecedor", plural: "Fornecedores" },
];
