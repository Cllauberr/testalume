import type { components } from "./api-types";

export const TERM_TYPES: { type: components["schemas"]["TermType"]; label: string; plural: string }[] = [
  { type: "Tag", label: "Tag", plural: "Tags" },
  { type: "Technology", label: "Tecnologia", plural: "Tecnologias" },
];
