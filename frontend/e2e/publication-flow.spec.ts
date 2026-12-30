import { expect, test, type APIRequestContext, type Page } from "@playwright/test";
import { execFileSync } from "node:child_process";
import { createHmac } from "node:crypto";
import { readdirSync, readFileSync } from "node:fs";
import path from "node:path";
import { apiEnvironment } from "../playwright.config";

const backend = path.resolve(process.cwd(), "../backend/src/Testalume.Api");
const password = "end-to-end-passphrase";
const run = Date.now().toString(36);

function emailToken(email: string): string {
  const directory = apiEnvironment.Testalume__DevelopmentEmailDirectory;
  const message = readdirSync(directory)
    .sort()
    .reverse()
    .map((file) => readFileSync(path.join(directory, file), "utf8"))
    .find((content) => content.startsWith(`to: ${email}\n`));
  return message!.match(/^token: (.+)$/m)![1];
}

function grant(email: string, role: string) {
  execFileSync(
    "dotnet",
    ["bin/Debug/net10.0/Testalume.Api.dll", "admin", "grant-role", email, role, "test-case-library", "e2e"],
    { cwd: backend, env: { ...process.env, ...apiEnvironment }, stdio: "pipe" },
  );
}

function totp(key: string): string {
  const alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
  const bits = [...key].map((c) => alphabet.indexOf(c).toString(2).padStart(5, "0")).join("");
  const secret = Buffer.from(bits.match(/.{8}/g)!.map((byte) => parseInt(byte, 2)));
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(Date.now() / 30_000)));
  const hash = createHmac("sha1", secret).update(counter).digest();
  const value = hash.readUInt32BE(hash[hash.length - 1] & 0x0f) & 0x7fffffff;
  return (value % 1_000_000).toString().padStart(6, "0");
}

async function register(page: Page, email: string) {
  await page.goto("/register");
  await page.getByLabel("E-mail").fill(email);
  await page.getByRole("button", { name: "Enviar instruções" }).click();
  await expect(page.getByRole("status")).toBeVisible();

  await page.goto(`/confirm?token=${emailToken(email)}`);
  await page.getByLabel("Senha").fill(password);
  await page.getByRole("button", { name: "Confirmar conta" }).click();
  await expect(page.getByRole("status")).toContainText("Conta confirmada");
}

async function signIn(page: Page, email: string) {
  await page.context().clearCookies();
  await page.goto("/login");
  await page.getByLabel("E-mail").fill(email);
  await page.getByLabel("Senha").fill(password);
  await page.getByRole("button", { name: "Entrar" }).click();
  await expect(page.getByRole("button", { name: "Sair" })).toBeVisible();
}

async function passwordStep(page: Page, email: string) {
  await page.getByLabel("E-mail").fill(email);
  await page.getByLabel("Senha").fill(password);
  await page.getByRole("button", { name: "Entrar" }).click();
  await expect(page.getByLabel("Tipo de código")).toBeVisible();
}

async function recoveryCodeStep(page: Page, code: string) {
  await page.getByLabel("Tipo de código").selectOption("recoveryCode");
  await page.getByLabel("Código", { exact: true }).fill(code);
  await page.getByRole("button", { name: "Verificar" }).click();
  await expect(page.getByRole("button", { name: "Sair" })).toBeVisible();
}

async function enableMfa(page: Page): Promise<string[]> {
  await page.goto("/account");
  await page.getByRole("button", { name: "Configurar segundo fator" }).click();
  const key = await page.getByTestId("totp-key").innerText();
  await page.getByLabel("Código").fill(totp(key));
  await page.getByRole("button", { name: "Ativar" }).click();
  const codes = page.getByRole("list", { name: "Códigos de recuperação" });
  await expect(codes).toBeVisible();
  return codes.locator("code").allInnerTexts();
}

/** Cria um administrador, entra com ele no navegador e devolve um token dele para a API. */
async function signInAsNewAdmin(page: Page, request: APIRequestContext, email: string): Promise<string> {
  await register(page, email);
  grant(email, "EditorialAdmin");
  await signIn(page, email);
  const [webCode, apiCode] = await enableMfa(page);
  await page.context().clearCookies();
  await page.goto("/login");
  await passwordStep(page, email);
  await recoveryCodeStep(page, webCode);
  return adminToken(request, email, apiCode);
}

async function adminToken(request: APIRequestContext, email: string, code: string): Promise<string> {
  const challenge = await call(request, "POST", "/identity/sessions", undefined, { email, password });
  const session = await call(request, "POST", "/identity/sessions/mfa", undefined, {
    challengeToken: challenge.body.challengeToken,
    code,
    method: "recoveryCode",
  });
  return session.body.accessToken;
}

async function call(request: APIRequestContext, method: string, url: string, token?: string, data?: unknown, ifMatch?: string) {
  const response = await request.fetch(`http://localhost:5099/api/v1${url}`, {
    method,
    data,
    headers: { ...(token && { Authorization: `Bearer ${token}` }), ...(ifMatch && { "If-Match": ifMatch }) },
  });
  expect(response.ok(), `${method} ${url}: ${response.status()}`).toBe(true);
  return { body: await response.json(), etag: response.headers().etag };
}

test("um caso de teste vai do rascunho à leitura pública", async ({ page, request }) => {
  const [admin, author, reviewer] = ["admin", "author", "reviewer"].map((name) => `${name}-${run}@example.test`);
  const category = `Autenticação ${run}`;
  const title = `Bloqueio após tentativas ${run}`;
  let apiRecoveryCode = "";

  for (const email of [admin, author, reviewer]) await register(page, email);
  grant(admin, "EditorialAdmin");
  grant(author, "Contributor");
  grant(reviewer, "Reviewer");

  await test.step("administrador ativa o segundo fator e cria a categoria", async () => {
    await signIn(page, admin);
    const [recoveryCode, apiCode] = await enableMfa(page);
    apiRecoveryCode = apiCode;

    // Um código errado invalida o desafio; um novo login precisa oferecer outro.
    await page.context().clearCookies();
    await page.goto("/login");
    await passwordStep(page, admin);
    await page.getByLabel("Código", { exact: true }).fill("000000");
    await page.getByRole("button", { name: "Verificar" }).click();
    await expect(page.getByRole("alert").filter({ hasText: "Código inválido" })).toBeVisible();
    await passwordStep(page, admin);
    await recoveryCodeStep(page, recoveryCode);

    await page.goto("/admin/categories");
    const form = page.locator("section", { has: page.getByRole("heading", { name: "Nova categoria" }) });
    await form.getByLabel("Nome").fill(category);
    await form.getByLabel("Slug").fill(`auth-${run}`);
    await form.getByRole("button", { name: "Criar categoria" }).click();
    await expect(page.getByRole("heading", { name: category })).toBeVisible();

    // A segunda gravação só passa com o ETag novo.
    for (const name of [`${category} editada`, category]) {
      const saved = page.locator("section", { has: page.locator(`input[name="slug"][value="auth-${run}"]`) });
      await saved.getByLabel("Nome").fill(name);
      await saved.getByRole("button", { name: "Salvar" }).click();
      await expect(page.getByRole("heading", { name, exact: true })).toBeVisible();
      await expect(saved.getByRole("status")).toContainText("Categoria salva");
    }
  });

  let versionPage = "";
  await test.step("autor cria e envia o rascunho", async () => {
    await signIn(page, author);
    await page.goto("/author/new");
    await page.getByLabel("Categoria").selectOption({ label: category });
    await page.getByLabel("Título", { exact: true }).fill(title);
    await page.getByLabel("Ação 1").fill("Errar a senha cinco vezes");
    await page.getByLabel("Resultado esperado 1").fill("O acesso fica bloqueado por cinco minutos");
    await page.getByRole("button", { name: "Criar rascunho" }).click();
    await expect(page.getByTestId("status")).toHaveText("Draft");

    versionPage = page.url();

    // A tela ainda não associa termos: a API os põe no rascunho e a tela precisa preservá-los.
    const draftUrl = new URL(page.url()).pathname.replace(/^\/author\/(.+)\/(\d+)$/, "/resources/$1/versions/$2");
    const taxonomyToken = await adminToken(request, admin, apiRecoveryCode);
    const termIds: string[] = [];
    for (const type of ["Tag", "Technology"]) {
      const term = { type, name: `${type} ${run}`, slug: `termo-${run}` };
      termIds.push((await call(request, "POST", "/terms", taxonomyToken, term)).body.termId);
    }
    const token = (await call(request, "POST", "/identity/sessions", undefined, { email: author, password })).body.accessToken;
    const draft = await call(request, "GET", draftUrl, token);
    await call(request, "PUT", draftUrl, token, { ...draft.body.content, termIds }, draft.etag);
    await page.reload();

    // Duas gravações seguidas confirmam que o ETag novo chega ao formulário.
    for (const summary of ["Primeira revisão", "Segunda revisão"]) {
      await page.getByRole("textbox", { name: "Resumo", exact: true }).fill(summary);
      await page.getByRole("button", { name: "Salvar rascunho" }).click();
      await expect(page.getByRole("status")).toContainText("Rascunho salvo");
      await expect(page.getByRole("button", { name: "Salvar rascunho" })).toBeEnabled();
    }

    await page.getByRole("button", { name: "Adicionar fonte" }).click();
    await page.getByLabel("URL da fonte 1").fill("https://example.test/fonte");
    await page.getByLabel("Título da fonte 1").fill("Fonte do caso");
    await page.getByRole("button", { name: "Salvar rascunho" }).click();
    await expect(async () => {
      const { sources } = (await call(request, "GET", draftUrl, token)).body.content;
      expect(sources).toMatchObject([{ url: "https://example.test/fonte", title: "Fonte do caso" }]);
    }).toPass({ timeout: 10_000 });
    await expect(page.getByRole("button", { name: "Salvar rascunho" })).toBeEnabled();

    const saved = (await call(request, "GET", draftUrl, token)).body.content;
    expect(saved.summary).toBe("Segunda revisão");
    expect([...saved.termIds].sort()).toEqual([...termIds].sort());

    await page.getByRole("button", { name: "Enviar para revisão" }).click();
    await expect(page.getByTestId("status")).toHaveText("InReview");
  });

  await test.step("revisor aprova", async () => {
    await signIn(page, reviewer);
    await page.goto("/review");
    await page.getByRole("link", { name: title }).click();
    await page.getByRole("button", { name: "Aprovar e publicar" }).click();
    await expect(page.getByRole("status")).toContainText("Decisão registrada");
  });

  await test.step("autor abre nova versão com a fonte e a remove", async () => {
    await signIn(page, author);
    await page.goto(versionPage);
    await page.getByRole("button", { name: "Criar nova versão" }).click();
    await expect(page.getByLabel("URL da fonte 1")).toHaveValue("https://example.test/fonte");
    await page.getByRole("button", { name: "Remover fonte 1" }).click();
    await page.getByRole("button", { name: "Salvar rascunho" }).click();
    await expect(page.getByRole("status")).toContainText("Rascunho salvo");
    await page.reload();
    await expect(page.getByTestId("status")).toHaveText("Draft");
    await expect(page.getByLabel("URL da fonte 1")).toHaveCount(0);
  });

  await test.step("visitante encontra o caso, sem tokens no navegador", async () => {
    await signIn(page, reviewer);
    const cookies = await page.context().cookies();
    expect(cookies).toHaveLength(1);
    expect(cookies[0]).toMatchObject({ name: "testalume_session", httpOnly: true, sameSite: "Lax" });
    expect(cookies[0].value).not.toContain(".");
    expect(await page.evaluate(() => localStorage.length + sessionStorage.length)).toBe(0);

    await page.context().clearCookies();
    await page.goto("/");
    await page.getByLabel("Pesquisar").fill(run);
    await page.getByRole("button", { name: "Buscar" }).click();
    await page.getByRole("link", { name: title }).click();
    await expect(page.getByText("O acesso fica bloqueado por cinco minutos")).toBeVisible();
    await expect(page.getByRole("heading", { name: "Arquivar" })).toHaveCount(0);
  });
});

test("editar uma categoria-filha mantém a mãe, mesmo com mais de uma página de categorias", async ({ page, request }) => {
  const token = await signInAsNewAdmin(page, request, `categories-${run}@example.test`);
  const categories = "/taxonomies/test-case-library/categories";
  const create = async (name: string, slug: string, parentCategoryId?: string) =>
    (await call(request, "POST", categories, token, { name, slug, parentCategoryId, isPublishable: false })).body.categoryId;
  for (let i = 0; i < 100; i++) await create(`Lote ${i}`, `lote-${run}-${i}`);
  const parentId = await create(`Zona ${run}`, `zona-${run}`);
  await create(`Filha ${run}`, `filha-${run}`, parentId);

  await page.goto("/admin/categories");
  const child = page.locator("section", { has: page.locator(`input[name="slug"][value="filha-${run}"]`) });
  await child.getByLabel("Nome").fill(`Filha editada ${run}`);
  await child.getByRole("button", { name: "Salvar" }).click();
  await expect(child.getByRole("status")).toContainText("Categoria salva");

  await page.reload();
  await expect(child.getByLabel("Nome")).toHaveValue(`Filha editada ${run}`);
  await expect(child.getByLabel("Categoria-pai")).toHaveValue(parentId);
});

test("administrador cria, renomeia, arquiva e reativa termos", async ({ page, request }) => {
  const token = await signInAsNewAdmin(page, request, `terms-${run}@example.test`);
  for (let i = 0; i < 100; i++) {
    await call(request, "POST", "/terms", token, { type: "Tag", name: `Lote ${i}`, slug: `lote-${run}-${i}` });
  }
  const slug = `zona-${run}`;
  const row = (tab: Page, type: string) =>
    tab.getByRole("region", { name: type }).getByRole("listitem").filter({ has: tab.locator(`input[name="slug"][value="${slug}"]`) });
  const tag = row(page, "Tags");
  const activeTags = async () => {
    const names: string[] = [];
    for (let number = 1, hasNext = true; hasNext; number++) {
      const { body } = await call(request, "GET", `/terms?type=Tag&pageSize=100&page=${number}`);
      names.push(...body.items.map((item: { name: string }) => item.name));
      hasNext = body.hasNext;
    }
    return names;
  };

  await page.getByRole("link", { name: "Tags e tecnologias" }).click();
  await expect(page.getByText("Renomear um termo vale na hora em todo conteúdo que o usa")).toBeVisible();
  const form = page.locator("section", { has: page.getByRole("heading", { name: "Novo termo" }) });

  await test.step("criar; o slug só se repete em outro tipo", async () => {
    await form.getByLabel("Nome").fill("   ");
    await form.getByLabel("Slug").fill(slug);
    await form.getByRole("button", { name: "Criar termo" }).click();
    await expect(form.getByRole("alert")).toContainText("Informe o nome e o slug");

    await form.getByLabel("Nome").fill(`Zona ${run}`);
    for (const [type, region] of [["Tag", "Tags"], ["Tecnologia", "Tecnologias"]]) {
      await form.getByLabel("Tipo").selectOption({ label: type });
      await form.getByRole("button", { name: "Criar termo" }).click();
      await expect(row(page, region)).toBeVisible();
      await expect(form.getByRole("status")).toContainText("Termo salvo");
    }
    await form.getByRole("button", { name: "Criar termo" }).click();
    await expect(form.getByRole("alert")).toContainText("Já existe um termo deste tipo com esse slug");
    await expect(form.getByLabel("Slug")).toHaveValue(slug);
  });

  await test.step("renomear, arquivar e reativar", async () => {
    await tag.getByLabel("Nome").fill(`Zona nova ${run}`);
    await tag.getByRole("button", { name: "Salvar" }).click();
    await expect(tag.getByRole("heading", { name: `Zona nova ${run}`, exact: true })).toBeVisible();
    await expect(tag.getByRole("status")).toContainText("Termo salvo");

    await tag.getByLabel("Ativo").uncheck();
    await tag.getByRole("button", { name: "Salvar" }).click();
    await expect(tag.getByRole("heading", { name: `Zona nova ${run} (arquivado)` })).toBeVisible();
    await expect(tag.getByRole("button", { name: "Salvar" })).toBeEnabled();
    expect(await activeTags()).not.toContain(`Zona nova ${run}`);

    await page.reload();
    await expect(tag.getByLabel("Ativo")).not.toBeChecked();
    await tag.getByLabel("Ativo").check();
    await tag.getByRole("button", { name: "Salvar" }).click();
    await expect(tag.getByRole("heading", { name: `Zona nova ${run}`, exact: true })).toBeVisible();
    expect(await activeTags()).toContain(`Zona nova ${run}`);
  });

  await test.step("edição com versão antiga avisa e mantém o que foi digitado", async () => {
    const other = await page.context().newPage();
    await other.goto("/admin/terms");
    await row(other, "Tags").getByLabel("Nome").fill(`Zona de outra aba ${run}`);
    await row(other, "Tags").getByRole("button", { name: "Salvar" }).click();
    await expect(row(other, "Tags").getByRole("status")).toContainText("Termo salvo");
    await other.close();

    await tag.getByLabel("Nome").fill(`Zona atrasada ${run}`);
    await tag.getByRole("button", { name: "Salvar" }).click();
    await expect(tag.getByRole("alert")).toContainText("Recarregue a página");
    await expect(tag.getByLabel("Nome")).toHaveValue(`Zona atrasada ${run}`);

    await page.reload();
    await expect(tag.getByLabel("Nome")).toHaveValue(`Zona de outra aba ${run}`);
  });
});

test("a página de termos exige permissão", async ({ page }) => {
  await page.goto("/admin/terms");
  await expect(page).toHaveURL(/\/login$/);

  const email = `no-terms-${run}@example.test`;
  await register(page, email);
  grant(email, "Contributor");
  await signIn(page, email);
  await expect(page.getByRole("link", { name: "Minhas contribuições" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Tags e tecnologias" })).toHaveCount(0);
  await page.goto("/admin/terms");
  await expect(page.getByRole("alert").filter({ hasText: "Você não tem acesso" })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Tags e tecnologias" })).toHaveCount(0);
});
