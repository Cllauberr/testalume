import type { components } from "./api-types";

type Details = components["schemas"]["TestCaseDetails"];

export const NOT_INFORMED = "Não informado";

export const TEST_TYPES: Record<NonNullable<Details["testType"]>, string> = {
  Functional: "Funcional",
  Performance: "Desempenho",
  Security: "Segurança",
  Accessibility: "Acessibilidade",
  Usability: "Usabilidade",
  Compatibility: "Compatibilidade",
};

export const RISKS: Record<NonNullable<Details["risk"]>, string> = {
  Low: "Baixo",
  Medium: "Médio",
  High: "Alto",
};
