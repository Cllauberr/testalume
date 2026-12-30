import "server-only";
import { notFound, redirect } from "next/navigation";
import { cache } from "react";
import type { components } from "./api-types";
import { accessToken, API_URL } from "./session";

export type Schemas = components["schemas"];
export type Me = Schemas["MeResponse"];

export type ApiResult<T> =
  | { ok: true; status: number; data: T; etag: string | null }
  | { ok: false; status: number; problem: Partial<Schemas["ProblemDetails"]>; retryAfter: number };

type Options = {
  method?: "GET" | "POST" | "PUT" | "DELETE";
  body?: unknown;
  ifMatch?: string;
  anonymous?: boolean;
};

export async function api<T>(path: string, options: Options = {}): Promise<ApiResult<T>> {
  const headers = new Headers();
  const token = options.anonymous ? null : await accessToken();
  if (token) headers.set("Authorization", `Bearer ${token}`);
  if (options.body !== undefined) headers.set("Content-Type", "application/json");
  if (options.ifMatch) headers.set("If-Match", options.ifMatch);

  const response = await fetch(`${API_URL}${path}`, {
    method: options.method ?? "GET",
    headers,
    body: options.body === undefined ? undefined : JSON.stringify(options.body),
    cache: "no-store",
  });
  const text = await response.text();
  const json = text ? JSON.parse(text) : undefined;

  return response.ok
    ? { ok: true, status: response.status, data: json as T, etag: response.headers.get("etag") }
    : {
        ok: false,
        status: response.status,
        problem: json ?? {},
        retryAfter: Number(response.headers.get("retry-after")) || 0,
      };
}

/** Leitura para páginas: trata sessão ausente, recurso oculto e falhas inesperadas. */
export async function load<T>(path: string, options: Options = {}): Promise<{ data: T; etag: string | null }> {
  const result = await api<T>(path, options);
  if (result.ok) return result;
  if (result.status === 401) redirect("/login");
  if (result.status === 404 || result.status === 400) notFound();
  if (result.status === 403) redirect("/?forbidden=1");
  throw new Error(`A API respondeu ${result.status}.`);
}

/**
 * Lê todas as páginas de uma listagem; `path` já traz algum filtro na consulta.
 * Um item novo durante a leitura empurra outro para a página seguinte: `key` evita que ele se repita.
 */
export async function loadAll<T>(path: string, key: keyof T, options: Options = {}): Promise<T[]> {
  const items = new Map<T[keyof T], T>();
  for (let page = 1; ; page++) {
    const { data } = await load<{ items: T[]; hasNext: boolean }>(`${path}&page=${page}&pageSize=100`, options);
    for (const item of data.items) items.set(item[key], item);
    if (!data.hasNext) return [...items.values()];
  }
}

export function loadActiveTerms(): Promise<Schemas["TermSummary"][]> {
  return loadAll("/api/v1/terms?includeArchived=false", "termId", { anonymous: true });
}

export const getMe = cache(async (): Promise<Me | null> => {
  if (!(await accessToken())) return null;
  const result = await api<Me>("/api/v1/identity/me");
  return result.ok ? result.data : null;
});

export function hasRole(me: Me | null, ...roles: Me["roles"][number]["role"][]): boolean {
  return me?.roles.some((item) => roles.includes(item.role)) ?? false;
}

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export function isId(value: string): boolean {
  return GUID.test(value);
}

/** Só identificadores bem formados entram em URLs da API. */
export function id(value: unknown): string {
  if (typeof value !== "string" || !isId(value)) notFound();
  return value;
}

export function versionNumber(value: unknown): number {
  const number = Number(value);
  if (!Number.isInteger(number) || number < 1) notFound();
  return number;
}
