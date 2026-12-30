"use server";

// O Next valida a origem das Server Actions; com cookie SameSite isso protege contra CSRF.
import { revalidatePath } from "next/cache";
import { redirect } from "next/navigation";
import { api, id, loadActiveTerms, versionNumber, type ApiResult, type Schemas } from "./api";
import type { FormState } from "./form-state";
import { createSession, destroySession } from "./session";
import { MAX_TERMS } from "./term-types";

const MODULE = "test-case-library";

// O formulário envia quebra de linha como CRLF, o que mudaria o texto e contaria duas vezes no limite.
function text(data: FormData, name: string): string {
  return String(data.get(name) ?? "").replaceAll("\r\n", "\n").trim();
}

function optional(data: FormData, name: string): string | undefined {
  return text(data, name) || undefined;
}

function failure(result: Extract<ApiResult<unknown>, { ok: false }>, fallback?: string): FormState {
  const fields = Object.entries(result.problem.errors ?? {})
    .map(([field, messages]) => `${field}: ${messages.join(" ")}`)
    .join(" ");
  const message =
    fallback ??
    {
      400: "Revise os dados informados.",
      401: "Sua sessão expirou ou as credenciais são inválidas.",
      403: "Você não tem permissão para esta operação.",
      404: "Item não encontrado.",
      409: "A operação não é possível no estado atual.",
      412: "O conteúdo mudou desde que foi aberto. Recarregue a página.",
      413: "O conteúdo excede o limite de 128 KiB.",
      429: "Muitas tentativas. Aguarde um minuto.",
    }[result.status] ??
    "Não foi possível concluir a operação.";
  return { error: [message, result.problem.detail, fields].filter(Boolean).join(" ") };
}

export async function register(_: FormState, data: FormData): Promise<FormState> {
  const result = await api("/api/v1/identity/registrations", {
    method: "POST",
    anonymous: true,
    body: { email: text(data, "email") },
  });
  return result.ok ? { message: "Se o e-mail puder ser cadastrado, enviamos as instruções." } : failure(result);
}

export async function confirmEmail(_: FormState, data: FormData): Promise<FormState> {
  const result = await api("/api/v1/identity/email-verifications/confirmations", {
    method: "POST",
    anonymous: true,
    body: { token: text(data, "token"), password: String(data.get("password") ?? "") },
  });
  if (!result.ok) return failure(result, "O link é inválido ou expirou, ou a senha tem menos de 12 caracteres.");
  redirect("/login?confirmed=1");
}

export async function login(_: FormState, data: FormData): Promise<FormState> {
  const result = await api<Schemas["SessionTokens"] | Schemas["MfaChallenge"]>("/api/v1/identity/sessions", {
    method: "POST",
    anonymous: true,
    body: { email: text(data, "email"), password: String(data.get("password") ?? "") },
  });
  if (!result.ok) return failure(result, result.status === 401 ? "E-mail ou senha inválidos." : undefined);
  if (result.data.status === "mfaRequired") return { challengeToken: result.data.challengeToken };

  await createSession(result.data);
  redirect(result.data.mfaEnrollmentRequired ? "/account" : "/");
}

export async function completeMfa(_: FormState, data: FormData): Promise<FormState> {
  const challengeToken = text(data, "challengeToken");
  const result = await api<Schemas["SessionTokens"]>("/api/v1/identity/sessions/mfa", {
    method: "POST",
    anonymous: true,
    body: { challengeToken, code: text(data, "code"), method: text(data, "method") },
  });
  // O desafio vale uma única tentativa.
  if (!result.ok) {
    return { ...failure(result, "Código inválido. Entre novamente com e-mail e senha."), challengeToken };
  }

  await createSession(result.data);
  redirect("/");
}

export async function logout(): Promise<void> {
  await api("/api/v1/identity/sessions/current", { method: "DELETE" });
  await destroySession();
  redirect("/");
}

export async function requestPasswordReset(_: FormState, data: FormData): Promise<FormState> {
  const result = await api("/api/v1/identity/password-resets", {
    method: "POST",
    anonymous: true,
    body: { email: text(data, "email") },
  });
  return result.ok ? { message: "Se houver uma conta com este e-mail, enviamos as instruções." } : failure(result);
}

export async function resetPassword(_: FormState, data: FormData): Promise<FormState> {
  const result = await api("/api/v1/identity/password-resets/confirmations", {
    method: "POST",
    anonymous: true,
    body: { token: text(data, "token"), newPassword: String(data.get("password") ?? "") },
  });
  if (!result.ok) return failure(result, "O link é inválido ou expirou, ou a senha tem menos de 12 caracteres.");
  redirect("/login?reset=1");
}

export async function totp(state: FormState, data: FormData): Promise<FormState> {
  const code = text(data, "code");
  if (!code) {
    const started = await api<Schemas["TotpEnrollmentResponse"]>("/api/v1/identity/me/mfa/totp", { method: "POST" });
    return started.ok ? started.data : failure(started, "Entre novamente antes de ativar o segundo fator.");
  }

  const result = await api<Schemas["RecoveryCodesResponse"]>("/api/v1/identity/me/mfa/totp/confirmations", {
    method: "POST",
    body: { code },
  });
  if (result.ok) return { recoveryCodes: result.data.recoveryCodes };
  const locked = result.problem.code === "account_locked";
  return { ...state, ...failure(result, locked ? "Conta bloqueada por excesso de tentativas." : "Código inválido.") };
}

function content(data: FormData) {
  const actions = data.getAll("action").map(String);
  const results = data.getAll("expectedResult").map(String);
  const urls = data.getAll("sourceUrl").map(String);
  const source = (name: string, index: number) => String(data.getAll(name)[index] ?? "").trim() || undefined;

  return {
    title: text(data, "title"),
    summary: text(data, "summary") || null,
    language: text(data, "language"),
    changeSummary: text(data, "changeSummary") || null,
    origin: text(data, "origin"),
    aiAssisted: data.get("aiAssisted") === "on",
    details: {
      kind: "test-case",
      objective: text(data, "objective") || null,
      testType: text(data, "testType") || null,
      risk: text(data, "risk") || null,
      priority: text(data, "priority"),
      preconditions: text(data, "preconditions")
        .split("\n")
        .map((line) => line.trim())
        .filter(Boolean),
      steps: actions.map((action, index) => ({ order: index + 1, action, expectedResult: results[index] ?? "" })),
    },
    sources: urls
      .map((url, index) => ({
        url: url.trim(),
        title: source("sourceTitle", index) ?? "",
        publisher: source("sourcePublisher", index),
        author: source("sourceAuthor", index),
        accessedAt: source("sourceAccessedAt", index) ?? new Date().toISOString(),
        sourceVersion: source("sourceVersion", index),
        license: source("sourceLicense", index),
      }))
      .filter((item) => item.url || item.title),
    termIds: data.getAll("termId").map(String),
  };
}

function tooManyTerms(data: FormData): FormState | null {
  const count = data.getAll("termId").length;
  return count > MAX_TERMS
    ? { error: `Escolha no máximo ${MAX_TERMS} termos, somando tags, tecnologias e fornecedores. Você marcou ${count}.` }
    : null;
}

/**
 * Explica a recusa causada por termos arquivados depois que a tela abriu. `kept` são os que a versão já usa.
 * Outra versão do recurso pode usar um dos citados, e a API o aceitaria: a mensagem não diz qual foi recusado.
 */
async function contentFailure(
  result: Extract<ApiResult<unknown>, { ok: false }>,
  data: FormData,
  kept: Schemas["TermSummary"][] = [],
): Promise<FormState> {
  // Erro em campo vem em `errors`; a recusa de um termo, não.
  if (result.status !== 400 || result.problem.errors) return failure(result);
  const allowed = new Set([...(await loadActiveTerms()), ...kept].map((term) => term.termId));
  const archived = data.getAll("termId").map(String).filter((termId) => !allowed.has(termId));
  if (archived.length === 0) return failure(result);
  const names = archived.map((termId) => text(data, `termName:${termId}`) || "termo sem nome").join(", ");
  return {
    error: `Estes termos foram arquivados: ${names}. Só continua valendo o que alguma versão deste caso já usa; desmarque os outros e salve de novo.`,
  };
}

export async function createResource(_: FormState, data: FormData): Promise<FormState> {
  const excess = tooManyTerms(data);
  if (excess) return excess;
  const result = await api<Schemas["VersionResponse"]>("/api/v1/resources", {
    method: "POST",
    body: { moduleKey: MODULE, categoryId: text(data, "categoryId"), initialVersion: content(data) },
  });
  if (!result.ok) return contentFailure(result, data);
  redirect(`/author/${result.data.resourceId}/${result.data.versionNumber}`);
}

export async function saveDraft(_: FormState, data: FormData): Promise<FormState> {
  const excess = tooManyTerms(data);
  if (excess) return excess;
  const path = `/api/v1/resources/${id(data.get("resourceId"))}/versions/${versionNumber(data.get("versionNumber"))}`;
  const result = await api(path, { method: "PUT", ifMatch: text(data, "etag"), body: content(data) });
  if (!result.ok) {
    const current = await api<Schemas["VersionResponse"]>(path);
    return contentFailure(result, data, current.ok ? current.data.terms : []);
  }
  revalidatePath("/author", "layout");
  return { message: "Rascunho salvo." };
}

export async function submitDraft(_: FormState, data: FormData): Promise<FormState> {
  const path = `/api/v1/resources/${id(data.get("resourceId"))}/versions/${versionNumber(data.get("versionNumber"))}`;
  const result = await api(`${path}/submissions`, { method: "POST", ifMatch: text(data, "etag") });
  if (!result.ok) return failure(result);
  revalidatePath("/author", "layout");
  return { message: "Versão enviada para revisão." };
}

export async function newVersion(_: FormState, data: FormData): Promise<FormState> {
  const resource = `/api/v1/resources/${id(data.get("resourceId"))}`;
  const base = await api<Schemas["VersionResponse"]>(`${resource}/versions/${versionNumber(data.get("versionNumber"))}`);
  if (!base.ok) return failure(base);
  const result = await api<Schemas["VersionResponse"]>(`${resource}/versions`, { method: "POST", body: base.data.content });
  if (!result.ok) return failure(result);
  redirect(`/author/${result.data.resourceId}/${result.data.versionNumber}`);
}

export async function decide(_: FormState, data: FormData): Promise<FormState> {
  const submission = `/api/v1/moderation/submissions/${id(data.get("submissionId"))}`;
  const comment = optional(data, "comment");
  const decision = text(data, "decision");
  const result = await api(
    `${submission}/${decision === "approve" ? "approve" : decision === "reject" ? "reject" : "request-changes"}`,
    {
      method: "POST",
      body: decision === "reject" ? { justification: comment ?? "" } : { comment },
    },
  );
  if (!result.ok) return failure(result);
  redirect("/review?decided=1");
}

export async function appeal(_: FormState, data: FormData): Promise<FormState> {
  const submissionId = text(data, "submissionId");
  const path = submissionId
    ? `/api/v1/moderation/submissions/${id(submissionId)}/appeals`
    : `/api/v1/resources/${id(data.get("resourceId"))}/appeals`;
  const result = await api(path, { method: "POST", body: { justification: text(data, "justification") } });
  if (!result.ok) return failure(result);
  revalidatePath("/author", "layout");
  return { message: "Apelação registrada." };
}

export async function decideAppeal(_: FormState, data: FormData): Promise<FormState> {
  const result = await api(`/api/v1/moderation/appeals/${id(data.get("appealId"))}/decision`, {
    method: "POST",
    body: { decision: text(data, "decision"), reason: text(data, "reason") },
  });
  if (!result.ok) return failure(result);
  revalidatePath("/review", "layout");
  return { message: "Apelação decidida." };
}

function waitTime(seconds: number): string {
  const [value, unit] = seconds > 3600 ? [seconds / 3600, "hour"] : [seconds / 60, "minute"];
  return new Intl.NumberFormat("pt-BR", { style: "unit", unit, unitDisplay: "long" }).format(Math.ceil(value));
}

export async function reportResource(_: FormState, data: FormData): Promise<FormState> {
  const result = await api(`/api/v1/resources/${id(data.get("resourceId"))}/reports`, {
    method: "POST",
    body: { reason: text(data, "reason"), comment: text(data, "comment") },
  });
  if (result.ok) return { message: "Aviso enviado para a equipe de revisão. Obrigado!" };
  const wait = result.retryAfter ? `em cerca de ${waitTime(result.retryAfter)}` : "mais tarde";
  const messages: Record<number, string> = {
    400: "Escolha um motivo e explique o que está errado em até 1.000 caracteres.",
    404: "Este conteúdo não está mais disponível, então o aviso não foi enviado.",
    409: "Você já tem um aviso aberto sobre este conteúdo. Aguarde a equipe de revisão encerrá-lo para enviar outro.",
    429: `Você atingiu o limite de avisos por conta em 24 horas. Tente de novo ${wait}.`,
  };
  const error = messages[result.status];
  return error ? { error } : failure(result);
}

export async function resolveReport(_: FormState, data: FormData): Promise<FormState> {
  const result = await api(`/api/v1/moderation/reports/${id(data.get("reportId"))}/resolution`, {
    method: "POST",
    body: { resolution: text(data, "resolution"), note: text(data, "note") || null },
  });
  if (result.ok) redirect("/review/reports?resolved=1");
  const messages: Record<number, string> = {
    403: "Quem enviou o aviso ou é autor do conteúdo não pode encerrá-lo. Deixe para outra pessoa da equipe.",
    404: "Este aviso não existe ou você não tem mais acesso a ele.",
    409: "Este aviso já foi encerrado por outra pessoa. Recarregue a página para atualizar a fila.",
  };
  const error = messages[result.status];
  return error ? { error } : failure(result);
}

export async function changeAvailability(_: FormState, data: FormData): Promise<FormState> {
  const resource = `/api/v1/resources/${id(data.get("resourceId"))}`;
  const justification = text(data, "justification");
  const operation = text(data, "operation");
  const result =
    operation === "block"
      ? await api(`${resource}/emergency-block`, {
          method: "PUT",
          body: { justification, incidentReference: text(data, "incidentReference") },
        })
      : await api(`${resource}/archive`, { method: "POST", body: { justification } });
  if (!result.ok) return failure(result);
  redirect("/?removed=1");
}

export async function saveCategory(_: FormState, data: FormData): Promise<FormState> {
  const categoryId = text(data, "categoryId");
  const path = `/api/v1/taxonomies/${MODULE}/categories${categoryId ? `/${id(categoryId)}` : ""}`;
  const result = await api(path, {
    method: categoryId ? "PUT" : "POST",
    ifMatch: optional(data, "etag"),
    body: {
      name: text(data, "name"),
      slug: text(data, "slug"),
      parentCategoryId: text(data, "parentCategoryId") || null,
      isPublishable: data.get("isPublishable") === "on",
    },
  });
  if (!result.ok) return failure(result);
  revalidatePath("/admin/categories");
  return { message: "Categoria salva." };
}

export async function saveTerm(_: FormState, data: FormData): Promise<FormState> {
  const termId = text(data, "termId");
  const term = { name: text(data, "name"), slug: text(data, "slug") };
  const result = termId
    ? await api(`/api/v1/terms/${id(termId)}`, {
        method: "PUT",
        ifMatch: text(data, "etag"),
        body: { ...term, isActive: data.get("isActive") === "on" },
      })
    : await api("/api/v1/terms", { method: "POST", body: { ...term, type: text(data, "type") } });
  if (!result.ok) {
    const messages: Record<number, string> = {
      400: "Informe o nome e o slug. O slug aceita só letras minúsculas sem acento, números e hifens entre eles.",
      409: "Já existe um termo deste tipo com esse slug, talvez arquivado. Reative-o ou escolha outro slug.",
    };
    return failure(result, messages[result.status]);
  }
  revalidatePath("/admin/terms");
  return { message: "Termo salvo." };
}
