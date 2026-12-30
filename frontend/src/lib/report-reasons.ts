import type { components } from "./api-types";

export const REPORT_REASONS: Record<components["schemas"]["ReportReason"], string> = {
  Incorrect: "Conteúdo incorreto",
  Outdated: "Conteúdo desatualizado",
  SourceProblem: "Problema na fonte",
  Other: "Outro",
};
