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

/** Cria dados em lotes: a API de teste não usa pool, e todos de uma vez esgotariam as conexões do banco. */
async function createMany(count: number, create: (index: number) => Promise<unknown>) {
  for (let start = 0; start < count; start += 10) {
    await Promise.all(Array.from({ length: Math.min(10, count - start) }, (_, offset) => create(start + offset)));
  }
}

/** Caminho na API da versão aberta em `/author/<recurso>/<versão>`. */
function versionUrl(page: Page): string {
  return new URL(page.url()).pathname.replace(/^\/author\/(.+)\/(\d+)$/, "/resources/$1/versions/$2");
}

async function archive(request: APIRequestContext, token: string, term: { termId: string; name: string; slug: string; etag: string }) {
  await call(request, "PUT", `/terms/${term.termId}`, token, { name: term.name, slug: term.slug, isActive: false }, term.etag);
}

/** Conteúdo de um caso de teste mínimo, com o que cada teste quiser mudar. */
function caseContent(title: string, changes: { summary?: string; objective?: string; action?: string; termIds?: string[] } = {}) {
  return {
    title,
    summary: changes.summary ?? null,
    language: "pt-BR",
    changeSummary: null,
    origin: "Original",
    aiAssisted: false,
    details: {
      kind: "test-case",
      objective: changes.objective ?? null,
      testType: null,
      risk: null,
      priority: "P2",
      preconditions: [],
      steps: [{ order: 1, action: changes.action ?? "Agir", expectedResult: "Resultado" }],
    },
    sources: [],
    termIds: changes.termIds ?? [],
  };
}

/** Envia e aprova uma versão pela API. */
async function publishVersion(request: APIRequestContext, author: string, reviewer: string, version: Awaited<ReturnType<typeof call>>) {
  const { resourceId, versionNumber } = version.body;
  const submission = await call(request, "POST", `/resources/${resourceId}/versions/${versionNumber}/submissions`, author, undefined, version.etag);
  await call(request, "POST", `/moderation/submissions/${submission.body.submissionId}/approve`, reviewer, {});
}

async function expectNoSideScroll(page: Page) {
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth), page.url()).toBe(0);
}

const termsTitle = "Tags, tecnologias e fornecedores";

test("um caso de teste vai do rascunho à leitura pública", async ({ page, request }) => {
  const [admin, author, reviewer] = ["admin", "author", "reviewer"].map((name) => `${name}-${run}@example.test`);
  const category = `Autenticação ${run}`;
  const title = `Bloqueio após tentativas ${run}`;
  const [tag, technology, vendor] = [`Tag ${run}`, `Technology ${run}`, `Vendor ${run}`];
  let taxonomyToken = "";
  const terms: { termId: string; name: string; slug: string; etag: string }[] = [];

  for (const email of [admin, author, reviewer]) await register(page, email);
  grant(admin, "EditorialAdmin");
  grant(author, "Contributor");
  grant(reviewer, "Reviewer");

  await test.step("administrador ativa o segundo fator e cria a categoria e o fornecedor", async () => {
    await signIn(page, admin);
    const [recoveryCode, apiCode] = await enableMfa(page);
    taxonomyToken = await adminToken(request, admin, apiCode);
    for (const [type, name] of [["Tag", tag], ["Technology", technology]]) {
      terms.push((await call(request, "POST", "/terms", taxonomyToken, { type, name, slug: `termo-${run}` })).body);
    }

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

    await page.goto("/admin/terms");
    const termForm = page.locator("section", { has: page.getByRole("heading", { name: "Novo termo" }) });
    await termForm.getByLabel("Tipo").selectOption({ label: "Fornecedor" });
    await termForm.getByLabel("Nome").fill(vendor);
    await termForm.getByLabel("Slug").fill(`termo-${run}`);
    await termForm.getByRole("button", { name: "Criar termo" }).click();
    await expect(page.getByRole("region", { name: "Fornecedores" }).getByRole("heading", { name: vendor })).toBeVisible();
    const vendors = (await call(request, "GET", "/terms?type=Vendor&includeArchived=true&pageSize=100", taxonomyToken)).body.items;
    terms.push(vendors.find((term: { name: string }) => term.name === vendor));
  });

  // Duas linhas, para notar se o formulário mudar a quebra.
  const objective = "Conta bloqueada\nnão aceita a senha certa";
  const expectDetails = async (tab: Page) => {
    await expect(tab.getByRole("region", { name: "Objetivo" })).toContainText("não aceita a senha certa");
    await expect(tab.getByText("Tipo de teste: Segurança")).toBeVisible();
    await expect(tab.getByText("Risco: Alto")).toBeVisible();
  };

  let versionPage = "";
  let token = "";
  const termIds = () => terms.map((term) => term.termId).sort();
  await test.step("autor cria e envia o rascunho", async () => {
    await signIn(page, author);
    await page.goto("/author/new");
    await page.getByLabel("Categoria").selectOption({ label: category });
    await page.getByLabel("Título", { exact: true }).fill(title);
    for (const label of ["Tipo de teste", "Risco"]) {
      await expect(page.getByLabel(label)).toHaveValue("");
      await expect(page.getByLabel(label).getByRole("option").first()).toHaveText("Não informado");
    }
    for (const label of ["Prioridade", "Risco"]) {
      await expect(page.getByLabel(label)).toHaveAccessibleDescription(/Prioridade é a ordem de execução; risco é o impacto/);
    }
    await page.getByLabel("Ação 1").fill("Errar a senha cinco vezes");
    await page.getByLabel("Resultado esperado 1").fill("O acesso fica bloqueado por cinco minutos");
    await page.getByRole("group", { name: "Tags" }).getByLabel(tag).check();
    await page.getByRole("group", { name: "Tecnologias" }).getByLabel(technology).check();
    await page.getByRole("group", { name: "Fornecedores" }).getByLabel(vendor).check();
    await page.getByRole("button", { name: "Criar rascunho" }).click();
    await expect(page.getByTestId("status")).toHaveText("Draft");
    await expect(page.getByLabel(tag)).toBeChecked();
    await expect(page.getByLabel(technology)).toBeChecked();
    await expect(page.getByLabel(vendor)).toBeChecked();

    versionPage = page.url();

    const draftUrl = versionUrl(page);
    token = (await call(request, "POST", "/identity/sessions", undefined, { email: author, password })).body.accessToken;

    // Todos começam vazios; esvaziar um campo preenchido também precisa chegar à API.
    const optionalContent = async () => {
      const { summary, changeSummary, details } = (await call(request, "GET", draftUrl, token)).body.content;
      return [summary, changeSummary, details.preconditions, details.objective, details.testType, details.risk];
    };
    expect(await optionalContent()).toEqual([null, null, [], null, null, null]);
    for (const [value, expected] of [
      ["Texto", ["Texto", "Texto", ["Texto"], "Texto", "Security", "High"]],
      ["", [null, null, [], null, null, null]],
    ] as const) {
      for (const name of [/^Resumo$/, /^Resumo da alteração/, /^Pré-condições/, /^Objetivo/]) await page.getByRole("textbox", { name }).fill(value);
      await page.getByLabel("Tipo de teste").selectOption(value && "Segurança");
      await page.getByLabel("Risco").selectOption(value && "Alto");
      await page.getByRole("button", { name: "Salvar rascunho" }).click();
      await expect(async () => expect(await optionalContent()).toEqual(expected)).toPass({ timeout: 10_000 });
      await expect(page.getByRole("button", { name: "Salvar rascunho" })).toBeEnabled();
    }

    // As gravações seguintes, de outros campos, não podem alterá-los.
    await page.getByLabel(/^Objetivo/).fill(objective);
    await page.getByLabel("Tipo de teste").selectOption("Segurança");
    await page.getByLabel("Risco").selectOption("Alto");

    // No limite exato, a quebra de linha só cabe se contar como um caractere.
    const longest = `${"linha\n".repeat(333)}fi`;
    expect(longest).toHaveLength(2000);
    // Duas gravações seguidas confirmam que o ETag novo chega ao formulário.
    for (const summary of [longest, "Segunda revisão"]) {
      await page.getByRole("textbox", { name: "Resumo", exact: true }).fill(summary);
      await page.getByRole("button", { name: "Salvar rascunho" }).click();
      await expect(async () => expect((await optionalContent())[0]).toBe(summary)).toPass({ timeout: 10_000 });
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
    expect(saved.details).toMatchObject({ objective, testType: "Security", risk: "High" });
    expect([...saved.termIds].sort()).toEqual(termIds());

    await page.getByRole("button", { name: "Enviar para revisão" }).click();
    await expect(page.getByTestId("status")).toHaveText("InReview");
  });

  await test.step("revisor aprova", async () => {
    await signIn(page, reviewer);
    await page.goto("/review");
    await page.getByRole("link", { name: title }).click();
    await expectDetails(page);
    await expect(page.getByRole("region", { name: "Tags" }).getByRole("listitem")).toHaveText([tag]);
    await expect(page.getByRole("region", { name: "Tecnologias" }).getByRole("listitem")).toHaveText([technology]);
    await expect(page.getByRole("region", { name: "Fornecedores" }).getByRole("listitem")).toHaveText([vendor]);
    for (const name of [tag, technology, vendor]) await expect(page.getByRole("link", { name })).toHaveCount(0);
    await page.getByRole("button", { name: "Aprovar e publicar" }).click();
    await expect(page.getByRole("status")).toContainText("Decisão registrada");
  });

  await test.step("autor abre nova versão com a fonte e a remove; os termos ficam, mesmo o arquivado", async () => {
    await archive(request, taxonomyToken, terms[2]);
    await signIn(page, author);
    await page.goto(versionPage);
    await page.getByRole("button", { name: "Criar nova versão" }).click();
    await expect(page.getByLabel("URL da fonte 1")).toHaveValue("https://example.test/fonte");
    await expect(page.getByLabel(tag)).toBeChecked();
    await expect(page.getByLabel(technology)).toBeChecked();
    await expect(page.getByLabel(`${vendor} (arquivado)`)).toBeChecked();
    await page.getByRole("button", { name: "Remover fonte 1" }).click();
    await page.getByRole("button", { name: "Salvar rascunho" }).click();
    await expect(page.getByRole("status")).toContainText("Rascunho salvo");
    await page.reload();
    await expect(page.getByTestId("status")).toHaveText("Draft");
    await expect(page.getByLabel("URL da fonte 1")).toHaveCount(0);
    const { versionNumber, content } = (await call(request, "GET", versionUrl(page), token)).body;
    expect(versionNumber).toBe(2);
    expect(content.details).toMatchObject({ objective, testType: "Security", risk: "High" });
    expect([...content.termIds].sort()).toEqual(termIds());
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
    await expect(page.getByLabel("Pesquisar")).toHaveAccessibleDescription(/nome das tags, tecnologias e fornecedores/);
    // Uma palavra só está no título; as outras, no nome da tecnologia.
    await page.getByLabel("Pesquisar").fill(`bloqueio ${technology}`);
    await page.getByRole("button", { name: "Buscar" }).click();
    await page.getByRole("link", { name: title }).click();
    await expect(page.getByText("O acesso fica bloqueado por cinco minutos")).toBeVisible();
    await expectDetails(page);
    await expect(page.getByRole("region", { name: "Tags" }).getByRole("listitem")).toHaveText([tag]);
    await expect(page.getByRole("region", { name: "Tecnologias" }).getByRole("listitem")).toHaveText([technology]);
    await expect(page.getByRole("region", { name: "Fornecedores" }).getByRole("listitem")).toHaveText([vendor]);
    for (const [index, name] of [tag, technology, vendor].entries()) {
      await expect(page.getByRole("link", { name })).toHaveAttribute("href", `/?termId=${terms[index].termId}`);
    }
    await expect(page.getByRole("heading", { name: "Arquivar" })).toHaveCount(0);
    await page.getByRole("link", { name: vendor }).click();
    await expect(page.getByRole("link", { name: title })).toBeVisible();
  });
});

test("escolher termos entre muitos, com limite, conflito e termo arquivado", async ({ page, request }) => {
  const email = `picker-${run}@example.test`;
  const token = await signInAsNewAdmin(page, request, email);
  grant(email, "Contributor");
  const create = async (type: string, name: string, slug: string) =>
    (await call(request, "POST", "/terms", token, { type, name, slug })).body;
  await createMany(20, (i) => create("Tag", `Escolha ${String(i).padStart(2, "0")} ${run}`, `escolha-${run}-${i}`));
  const far = await create("Tag", `Última opção ${run}`, `ultima-${run}`);
  const technology = await create("Technology", `Escolhida ${run}`, `escolhida-${run}`);
  const late = await create("Technology", `Arquivada depois ${run}`, `arquivada-depois-${run}`);
  const { categoryId } = (await call(request, "POST", "/taxonomies/test-case-library/categories", token, {
    name: `Escolha ${run}`,
    slug: `escolha-${run}`,
    parentCategoryId: null,
    isPublishable: true,
  })).body;
  const { resourceId } = (await call(request, "POST", "/resources", token, {
    moduleKey: "test-case-library",
    categoryId,
    initialVersion: caseContent(`Escolha de termos ${run}`, { termIds: [technology.termId] }),
  })).body;

  await page.goto(`/author/${resourceId}/1`);
  const draftUrl = versionUrl(page);
  const savedTerms = async () => (await call(request, "GET", draftUrl, token)).body.content.termIds as string[];
  const save = page.getByRole("button", { name: "Salvar rascunho" });
  const alert = page.locator("form").getByRole("alert");
  const tags = page.getByRole("group", { name: "Tags" });
  const farTag = tags.getByLabel(far.name);

  await test.step("o filtro acha um termo distante só com o teclado e não salva com Enter", async () => {
    let posts = 0;
    page.on("request", (sent) => (posts += sent.method() === "POST" ? 1 : 0));
    await expect(tags.getByRole("checkbox")).toHaveCount(20);
    await expect(farTag).toHaveCount(0);
    await tags.getByLabel("Filtrar tags").focus();
    await page.keyboard.type(`ULTIMA OPCAO ${run}`);
    await expect(tags.getByRole("checkbox")).toHaveCount(1);
    await page.keyboard.press("Enter");
    await page.keyboard.press("Tab");
    await page.keyboard.press("Space");
    await expect(farTag).toBeChecked();
    expect(posts).toBe(0);
  });

  await test.step("passar do limite avisa e mantém a escolha", async () => {
    await tags.getByLabel("Filtrar tags").fill(`escolha`);
    await expect(tags.getByRole("checkbox")).toHaveCount(21);
    for (const option of (await tags.getByRole("checkbox").all()).slice(0, 19)) await option.check();
    await save.click();
    await expect(alert).toHaveText("Escolha no máximo 20 termos, somando tags, tecnologias e fornecedores. Você marcou 21.");
    await expect(tags.getByRole("checkbox", { checked: true })).toHaveCount(20);
    await expect(page.getByLabel(technology.name)).toBeChecked();

    for (const option of (await tags.getByRole("checkbox").all()).slice(0, 19)) await option.uncheck();
    await save.click();
    await expect(page.getByRole("status")).toContainText("Rascunho salvo");
    expect((await savedTerms()).sort()).toEqual([far.termId, technology.termId].sort());
  });

  await test.step("edição simultânea avisa e mantém a escolha", async () => {
    const current = await call(request, "GET", draftUrl, token);
    await call(request, "PUT", draftUrl, token, { ...current.body.content, summary: "Outra aba" }, current.etag);
    await tags.getByRole("checkbox").first().check();
    await farTag.uncheck();
    await save.click();
    await expect(alert).toContainText("Recarregue a página");
    await expect(tags.getByRole("checkbox").first()).toBeChecked();
    await expect(farTag).not.toBeChecked();
  });

  await test.step("termo arquivado com a tela aberta é recusado pelo nome", async () => {
    await page.reload();
    await page.getByLabel(late.name).check();
    await archive(request, token, late);
    await save.click();
    await expect(alert).toHaveText(
      `Estes termos foram arquivados: ${late.name}. Só continua valendo o que alguma versão deste caso já usa; desmarque os outros e salve de novo.`,
    );
    await page.getByLabel(late.name).uncheck();
    await save.click();
    await expect(page.getByRole("status")).toContainText("Rascunho salvo");

    const other = await create("Technology", `Arquivada na criação ${run}`, `arquivada-na-criacao-${run}`);
    await page.goto("/author/new");
    await page.getByLabel("Categoria").selectOption(categoryId);
    await page.getByLabel("Título", { exact: true }).fill(`Recusado ${run}`);
    await page.getByLabel("Ação 1").fill("Agir");
    await page.getByLabel("Resultado esperado 1").fill("Resultado");
    await page.getByLabel(other.name).check();
    await archive(request, token, other);
    await page.getByRole("button", { name: "Criar rascunho" }).click();
    await expect(alert).toContainText(`Estes termos foram arquivados: ${other.name}.`);
    await page.locator(`input[name="termName:${other.termId}"]`).evaluate((input) => input.remove());
    await page.getByRole("button", { name: "Criar rascunho" }).click();
    await expect(alert).toContainText("Estes termos foram arquivados: termo sem nome.");
    await page.goto(`/author/${resourceId}/1`);
  });

  await test.step("termo arquivado fica até o autor removê-lo", async () => {
    await archive(request, token, far);
    await archive(request, token, technology);
    await page.reload();
    const archivedTag = tags.getByLabel(`${far.name} (arquivado)`);
    const archivedTechnology = page.getByRole("group", { name: "Tecnologias" }).getByLabel(`${technology.name} (arquivado)`);
    await expect(archivedTag).toBeChecked();
    await expect(archivedTechnology).toBeChecked();

    await archivedTag.uncheck();
    await save.click();
    await expect(page.getByRole("status")).toContainText("Rascunho salvo");
    await expect(archivedTag).toHaveCount(0);
    await expect(archivedTechnology).toBeChecked();
    expect(await savedTerms()).toEqual([technology.termId]);
  });
});

test("sem JavaScript, o autor se cadastra, entra, cria e salva; envio de outro site é recusado", async ({ page, request, browser }) => {
  const token = await signInAsNewAdmin(page, request, `nojs-admin-${run}@example.test`);
  // Tecnologias, porque sem JavaScript só aparecem os 20 primeiros termos, e os outros testes criam muitas tags.
  const create = async (name: string) =>
    (await call(request, "POST", "/terms", token, { type: "Technology", name: `${name} ${run}`, slug: `${name.toLowerCase()}-${run}` })).body;
  const [archived, kept] = [await create("Antiga"), await create("Mantida")];
  const { categoryId } = (await call(request, "POST", "/taxonomies/test-case-library/categories", token, {
    name: `Sem script ${run}`,
    slug: `sem-script-${run}`,
    parentCategoryId: null,
    isPublishable: true,
  })).body;

  const context = await browser.newContext({ javaScriptEnabled: false, baseURL: "http://localhost:3099" });
  const tab = await context.newPage();
  const author = `nojs-author-${run}@example.test`;
  const summary = tab.getByRole("textbox", { name: "Resumo", exact: true });
  const save = tab.getByRole("button", { name: "Salvar rascunho" });

  await test.step("cadastro, entrada, criação e gravação", async () => {
    await register(tab, author);
    grant(author, "Contributor");
    await signIn(tab, author);
    await tab.goto("/author/new");
    await tab.getByLabel("Categoria").selectOption(categoryId);
    await tab.getByLabel("Título", { exact: true }).fill(`Sem script ${run}`);
    await tab.getByLabel("Ação 1").fill("Agir");
    await tab.getByLabel("Resultado esperado 1").fill("Resultado");
    await tab.getByLabel(kept.name).check();
    await tab.getByRole("button", { name: "Criar rascunho" }).click();
    await expect(tab.getByTestId("status")).toHaveText("Draft");
  });

  await test.step("o mesmo envio só é aceito quando parte do próprio site", async () => {
    await summary.fill("Salvo sem script");
    const [sent] = await Promise.all([tab.waitForRequest((item) => item.method() === "POST"), save.click()]);
    await expect(tab.getByRole("status")).toContainText("Rascunho salvo");
    await expect(summary).toHaveValue("Salvo sem script");

    const { "content-type": type } = await sent.allHeaders();
    const resend = async (origin: string) => {
      const response = await context.request.post(sent.url(), {
        data: sent.postDataBuffer()!,
        headers: { "Content-Type": type, Origin: origin },
      });
      return response.status();
    };
    expect(await resend("http://localhost:3099")).toBe(200);
    for (const origin of ["http://outro.test", "null"]) expect(await resend(origin), origin).toBe(500);
  });

  await test.step("a recusa cita o termo arquivado, não outro escolhido", async () => {
    await tab.goto(tab.url());
    await tab.getByLabel(archived.name).check();
    await archive(request, token, archived);
    await save.click();
    await expect(tab.locator("form").getByRole("alert")).toContainText(`Estes termos foram arquivados: ${archived.name}.`);
  });

  await test.step("o endereço da página não vai para outros sites", async () => {
    expect((await tab.goto("/"))!.headers()["referrer-policy"]).toBe("same-origin");
  });
  await context.close();
});

test("filtrar o catálogo por termos, com busca, páginas e endereço inválido", async ({ page, request, browser }) => {
  const [author, reviewer] = ["filter-author", "filter-reviewer"].map((name) => `${name}-${run}@example.test`);
  const token = await signInAsNewAdmin(page, request, author);
  grant(author, "Contributor");
  await register(page, reviewer);
  grant(reviewer, "Reviewer");
  const reviewToken = (await call(request, "POST", "/identity/sessions", undefined, { email: reviewer, password })).body.accessToken;

  const create = async (type: string, name: string) =>
    (await call(request, "POST", "/terms", token, { type, name: `${name} ${run}`, slug: `${name.toLowerCase()}-${run}` })).body;
  const common = await create("Tag", "Abrangente");
  const rare = await create("Vendor", "Rara");
  const { categoryId } = (await call(request, "POST", "/taxonomies/test-case-library/categories", token, {
    name: `Filtro ${run}`,
    slug: `filtro-${run}`,
    parentCategoryId: null,
    isPublishable: true,
  })).body;
  const publish = async (title: string, termIds: string[], changes = {}) => {
    const initialVersion = caseContent(`${title} ${run}`, { termIds, ...changes });
    const version = await call(request, "POST", "/resources", token, { moduleKey: "test-case-library", categoryId, initialVersion });
    await publishVersion(request, token, reviewToken, version);
  };
  await publish("Especial", [common.termId, rare.termId]);
  await publish("Só a rara", [rare.termId]);
  await createMany(20, (i) => publish(`Comum ${i}`, [common.termId]));
  const word = "x".repeat(300);
  await publish(`Palavra longa ${word.slice(0, 150)}`, [], { summary: word, objective: word, action: word });

  const results = page.getByRole("main").getByRole("heading", { level: 2 }).getByRole("link");
  const filters = page.getByRole("region", { name: "Filtros ativos" });
  const search = page.getByRole("button", { name: "Buscar" });
  const openFilters = (tab: Page) => tab.getByText("Filtrar por tags, tecnologias e fornecedores").click();
  // Exato, para não achar também o link que remove o filtro.
  const term = (tab: Page, name: string) => tab.getByLabel(name, { exact: true });
  const query = () => new URL(page.url()).searchParams;
  await page.context().clearCookies();

  await test.step("o caso precisa ter todos os termos escolhidos", async () => {
    await page.goto("/");
    await openFilters(page);
    await term(page, common.name).check();
    await term(page, rare.name).check();
    await search.click();
    await expect(results).toHaveText([`Especial ${run}`]);
    await expect(filters.getByRole("listitem")).toHaveCount(2);
    expect(query().getAll("termId").sort()).toEqual([common.termId, rare.termId].sort());
    expect([...new Set(query().keys())].sort()).toEqual(["q", "termId"]);
  });

  await test.step("o filtro se mantém ao paginar; mudar a busca volta à primeira página", async () => {
    await filters.getByRole("link", { name: `Remover o filtro ${rare.name}` }).click();
    await expect(results).toHaveCount(20);
    await page.getByRole("link", { name: "Próxima" }).click();
    await expect(results).toHaveCount(1);
    await expect(filters).toContainText(common.name);
    expect(query().get("page")).toBe("2");

    await page.getByLabel("Pesquisar").fill("especial");
    await search.click();
    await expect(results).toHaveText([`Especial ${run}`]);
    expect(query().has("page")).toBe(false);
    expect(query().getAll("termId")).toEqual([common.termId]);

    await page.goBack();
    await expect(results).toHaveCount(1);
    expect(query().get("page")).toBe("2");
    await page.getByRole("link", { name: "Anterior" }).click();
    await expect(results).toHaveCount(20);
    await expect(term(page, common.name)).toBeChecked();
    await expect(term(page, rare.name)).not.toBeChecked();
  });

  await test.step("sem resultado, a página oferece limpar tudo", async () => {
    await page.getByLabel("Pesquisar").fill("inexistente");
    await search.click();
    await expect(page.getByText("Nenhum caso publicado atende à busca e aos filtros.")).toBeVisible();
    await page.getByRole("link", { name: "Limpar busca e filtros" }).click();
    await expect(results).toHaveCount(20);
    await expect(filters).toHaveCount(0);
    await expect(page.getByLabel("Pesquisar")).toHaveValue("");
    await expect(term(page, common.name)).not.toBeChecked();
  });

  await test.step("endereço com filtro inválido, repetido ou em excesso continua útil", async () => {
    await page.goto(`/?termId=abc&termId=${rare.termId}&termId=${rare.termId.toUpperCase()}`);
    await expect(page.getByText("O endereço tem um filtro inválido, que foi ignorado.")).toBeVisible();
    await expect(filters.getByRole("listitem")).toHaveCount(1);
    await expect(results).toHaveCount(2);

    const unknown = Array.from({ length: 5 }, (_, i) => `termId=00000000-0000-4000-8000-00000000000${i}`);
    await page.goto(`/?termId=${rare.termId}&${unknown.join("&")}`);
    await expect(page.getByText("O filtro aceita até 5 termos e há 6.")).toBeVisible();
    await filters.getByRole("link", { name: `Remover o filtro ${rare.name}` }).click();
    await expect(page.getByText("Nenhum caso publicado atende à busca e aos filtros.")).toBeVisible();
    await expect(filters.getByRole("listitem")).toHaveCount(5);
  });

  await test.step("com termos demais para listar, a página não cresce e oferece só limpar", async () => {
    const address = (count: number) =>
      `/?q=especial&${Array.from({ length: count }, (_, i) => `termId=00000000-0000-4000-8000-${String(i).padStart(12, "0")}`).join("&")}`;
    await page.goto(address(10));
    await expect(filters.getByRole("listitem")).toHaveCount(10);

    await page.goto(address(11));
    await expect(page.getByText("O filtro aceita até 5 termos e há 11.")).toBeVisible();
    await expect(page.getByText("Usar Buscar também descarta esses filtros.")).toBeVisible();
    await expect(filters).toHaveCount(0);
    await search.click();
    await expect(results).toHaveText([`Especial ${run}`]);
    expect(query().getAll("termId")).toEqual([]);

    await page.goto(address(11));
    await page.getByRole("link", { name: "Limpar busca e filtros" }).click();
    await expect(results).toHaveCount(20);

    const large = await (await page.goto(address(300)))!.body();
    expect(large.length).toBeLessThan(300_000);
  });

  await test.step("sem JavaScript, os termos do caso levam ao catálogo e o filtro funciona", async () => {
    const context = await browser.newContext({ javaScriptEnabled: false, baseURL: "http://localhost:3099" });
    const tab = await context.newPage();
    const links = tab.getByRole("main").getByRole("heading", { level: 2 }).getByRole("link");
    await tab.goto(`/?q=especial+${run}`);
    await links.click();
    await expect(tab.getByRole("region", { name: "Objetivo" })).toContainText("Não informado");
    await expect(tab.getByText("Tipo de teste: Não informado")).toBeVisible();
    await expect(tab.getByText("Risco: Não informado")).toBeVisible();
    await tab.getByRole("link", { name: rare.name }).click();
    await expect(links).toHaveCount(2);
    await openFilters(tab);
    await term(tab, common.name).check();
    await tab.getByRole("button", { name: "Buscar" }).click();
    await expect(links).toHaveText([`Especial ${run}`]);
    await context.close();
  });

  await test.step("palavra muito longa não cria rolagem lateral no celular", async () => {
    const size = page.viewportSize()!;
    await page.setViewportSize({ width: 360, height: 740 });
    await page.goto(`/?q=palavra+longa+${run}`);
    await expect(results).toHaveCount(1);
    await expectNoSideScroll(page);
    await results.click();
    await expect(page.getByRole("region", { name: "Objetivo" })).toContainText(word);
    await expectNoSideScroll(page);
    await page.setViewportSize(size);
  });

  await test.step("termo arquivado continua no filtro, sem nome, até ser removido", async () => {
    await archive(request, token, rare);
    await page.goto(`/?termId=${rare.termId}`);
    await expect(results).toHaveCount(2);
    await page.getByLabel("Pesquisar").fill("especial");
    await search.click();
    await expect(results).toHaveText([`Especial ${run}`]);
    await filters.getByRole("link", { name: "Remover o filtro Termo arquivado ou desconhecido" }).click();
    await expect(filters).toHaveCount(0);
    expect(query().get("q")).toBe("especial");
  });
});

test("avisar conteúdo incorreto e encerrar o aviso na fila", async ({ page, request, browser }) => {
  const [admin, reviewer, member] = ["report-admin", "report-reviewer", "report-member"].map((name) => `${name}-${run}@example.test`);
  const adminApi = await signInAsNewAdmin(page, request, admin);
  const adminCookies = await page.context().cookies();
  grant(admin, "Contributor");
  for (const email of [reviewer, member]) await register(page, email);
  grant(reviewer, "Reviewer");
  const [reviewerApi, memberApi] = await Promise.all([reviewer, member].map(async (email) =>
    (await call(request, "POST", "/identity/sessions", undefined, { email, password })).body.accessToken as string));
  const { categoryId } = (await call(request, "POST", "/taxonomies/test-case-library/categories", adminApi, {
    name: `Avisos ${run}`,
    slug: `avisos-${run}`,
    parentCategoryId: null,
    isPublishable: true,
  })).body;
  const resources: string[] = [];
  await createMany(12, async (i) => {
    const initialVersion = caseContent(`Avisado ${String(i).padStart(2, "0")} ${run}`);
    const version = await call(request, "POST", "/resources", adminApi, { moduleKey: "test-case-library", categoryId, initialVersion });
    await publishVersion(request, adminApi, reviewerApi, version);
    resources[i] = version.body.resourceId;
  });
  const [reported, , , , , , , , , , blocked, removed] = resources;

  const comment = page.getByLabel("O que está errado");
  const send = page.getByRole("button", { name: "Enviar aviso" });
  const alert = page.locator("form").getByRole("alert");
  const typed = `<b>Passo 1</b> ${"x".repeat(300)}\nfalta a senha`;
  const publicView = async () => {
    const { body, etag } = await call(request, "GET", `/resources/${reported}`);
    return { body, etag };
  };

  await test.step("visitante vê o convite para entrar, não o formulário", async () => {
    await page.context().clearCookies();
    await page.goto(`/resources/${reported}`);
    const invite = page.getByRole("main");
    await expect(invite.getByRole("link", { name: "Entre" })).toHaveAttribute("href", "/login");
    await expect(invite.getByRole("link", { name: "crie uma conta" })).toHaveAttribute("href", "/register");
    await expect(comment).toHaveCount(0);
    await page.goto("/review/reports");
    await expect(page).toHaveURL(/\/login$/);
  });

  await test.step("conta comum avisa, mas não acessa a fila", async () => {
    await signIn(page, member);
    await expect(page.getByRole("link", { name: "Avisos" })).toHaveCount(0);
    await page.goto("/review/reports");
    await expect(page.getByRole("alert").filter({ hasText: "Você não tem acesso" })).toBeVisible();

    await page.goto(`/resources/${reported}`);
    await expect(comment).toHaveAccessibleDescription(/Não inclua dados pessoais/);
    await comment.fill("   ");
    await send.click();
    await expect(alert).toHaveText("Escolha um motivo e explique o que está errado em até 1.000 caracteres.");
    await page.getByLabel("Motivo do aviso").selectOption({ label: "Conteúdo desatualizado" });
    await comment.fill(typed);
    await send.click();
    await expect(page.getByRole("status")).toContainText("Aviso enviado");
  });

  await test.step("aviso repetido, limite e conteúdo fora do ar explicam a recusa e mantêm o texto", async () => {
    await page.reload();
    await comment.fill("Outro texto");
    await send.click();
    await expect(alert).toHaveText(/^Você já tem um aviso aberto sobre este conteúdo\. .+ para enviar outro\.$/);
    await expect(comment).toHaveValue("Outro texto");

    for (const resourceId of resources.slice(1, 10)) {
      await call(request, "POST", `/resources/${resourceId}/reports`, memberApi, { reason: "Other", comment: "Aviso" });
    }
    await page.goto(`/resources/${blocked}`);
    await comment.fill("Além do limite");
    await send.click();
    await expect(alert).toHaveText("Você atingiu o limite de avisos por conta em 24 horas. Tente de novo em cerca de 24 horas.");
    await expect(comment).toHaveValue("Além do limite");

    await page.goto(`/resources/${removed}`);
    await call(request, "POST", `/resources/${removed}/archive`, adminApi, { justification: "Teste" });
    await comment.fill("Tarde demais");
    await send.click();
    await expect(alert).toHaveText("Este conteúdo não está mais disponível, então o aviso não foi enviado.");
    await expect(comment).toHaveValue("Tarde demais");
  });

  const second = await call(request, "POST", `/resources/${reported}/versions`, adminApi, caseContent(`Corrigido ${run}`));
  await publishVersion(request, adminApi, reviewerApi, second);
  const before = await publicView();
  const report = (tab: Page, index: number) =>
    tab.getByRole("main").getByRole("listitem").filter({ hasText: `Avisado ${String(index).padStart(2, "0")} ${run}` });
  const close = (tab: Page, index: number) => report(tab, index).getByRole("button", { name: "Encerrar aviso" }).click();

  await test.step("revisor vê o aviso como texto, sem saber quem avisou, e o encerra", async () => {
    await signIn(page, reviewer);
    await page.getByRole("link", { name: "Avisos" }).click();
    const first = report(page, 0);
    await expect(first).toContainText("Conteúdo desatualizado");
    await expect(first).toContainText("versão avisada: 1 · última versão publicada: 2");
    await expect(first).toContainText("<b>Passo 1</b>");
    await expect(first.locator("b")).toHaveCount(0);
    await expect(first.getByRole("link")).toHaveAttribute("href", `/resources/${reported}`);
    await expect(page.getByText("Se o link disser “Não encontrado”, o conteúdo saiu do ar")).toBeVisible();
    expect(await page.content()).not.toContain(member);

    const size = page.viewportSize()!;
    await page.setViewportSize({ width: 360, height: 740 });
    await expectNoSideScroll(page);
    await page.setViewportSize(size);

    await close(page, 0);
    await expect(page.getByRole("status")).toContainText("Aviso encerrado");
    await expect(first).toHaveCount(0);
    await report(page, 1).getByLabel("Resultado").selectOption({ label: "Descartar" });
    await close(page, 1);
    await expect(report(page, 1)).toHaveCount(0);
    expect(await publicView()).toEqual(before);
  });

  await test.step("aviso já encerrado ou inexistente explica a recusa e mantém a nota", async () => {
    const reportId = await report(page, 2).locator('input[name="reportId"]').inputValue();
    await call(request, "POST", `/moderation/reports/${reportId}/resolution`, reviewerApi, { resolution: "Dismissed" });
    await report(page, 2).getByLabel("Nota (opcional)").fill("Minha nota");
    await close(page, 2);
    await expect(report(page, 2).getByRole("alert")).toContainText("já foi encerrado por outra pessoa");
    await expect(report(page, 2).getByLabel("Nota (opcional)")).toHaveValue("Minha nota");

    await report(page, 3).locator('input[name="reportId"]').evaluate((input: HTMLInputElement) => (input.value = crypto.randomUUID()));
    await close(page, 3);
    await expect(report(page, 3).getByRole("alert")).toHaveText("Este aviso não existe ou você não tem mais acesso a ele.");
  });

  await test.step("sem JavaScript, avisar e encerrar funcionam; quem avisou não encerra, nem o autor", async () => {
    const context = await browser.newContext({ javaScriptEnabled: false, baseURL: "http://localhost:3099" });
    const tab = await context.newPage();
    await signIn(tab, reviewer);
    await tab.goto(`/resources/${blocked}`);
    await tab.getByLabel("O que está errado").fill("Sem script");
    await tab.getByRole("button", { name: "Enviar aviso" }).click();
    await expect(tab.getByRole("status")).toContainText("Aviso enviado");

    await tab.goto("/review/reports");
    await close(tab, 10);
    await expect(report(tab, 10).getByRole("alert")).toContainText("Quem enviou o aviso ou é autor do conteúdo não pode encerrá-lo");
    await close(tab, 4);
    await expect(tab.getByRole("status")).toContainText("Aviso encerrado");
    await expect(report(tab, 4)).toHaveCount(0);
    await context.close();

    await page.context().clearCookies();
    await page.context().addCookies(adminCookies);
    await page.goto("/review/reports");
    await close(page, 5);
    await expect(report(page, 5).getByRole("alert")).toContainText("Quem enviou o aviso ou é autor do conteúdo não pode encerrá-lo");
  });
});

test("editar uma categoria-filha mantém a mãe, mesmo com mais de uma página de categorias", async ({ page, request }) => {
  const token = await signInAsNewAdmin(page, request, `categories-${run}@example.test`);
  const categories = "/taxonomies/test-case-library/categories";
  const create = async (name: string, slug: string, parentCategoryId: string | null = null) =>
    (await call(request, "POST", categories, token, { name, slug, parentCategoryId, isPublishable: true })).body.categoryId;
  await createMany(100, (i) => create(`Lote ${i}`, `lote-${run}-${i}`));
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

  await child.getByLabel("Categoria-pai").selectOption("");
  await child.getByRole("button", { name: "Salvar" }).click();
  await expect(child.getByRole("status")).toContainText("Categoria salva");
  await page.reload();
  await expect(child.getByLabel("Nome")).toHaveValue(`Filha editada ${run}`);
  await expect(child.getByLabel("Categoria-pai")).toHaveValue("");

  await page.goto("/author/new");
  await page.getByLabel("Categoria").selectOption({ label: `Zona ${run}` });
});

test("administrador cria, renomeia, arquiva e reativa termos", async ({ page, request }) => {
  const token = await signInAsNewAdmin(page, request, `terms-${run}@example.test`);
  await createMany(100, (i) =>
    call(request, "POST", "/terms", token, { type: "Tag", name: `Lote ${i}`, slug: `lote-${run}-${i}` }));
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

  await page.getByRole("link", { name: termsTitle }).click();
  await expect(page.getByRole("heading", { name: termsTitle })).toBeVisible();
  await expect(page.getByText("Renomear um termo vale na hora em todo conteúdo que o usa")).toBeVisible();
  const form = page.locator("section", { has: page.getByRole("heading", { name: "Novo termo" }) });

  await test.step("criar; o slug só se repete em outro tipo", async () => {
    await form.getByLabel("Nome").fill("   ");
    await form.getByLabel("Slug").fill(slug);
    await form.getByRole("button", { name: "Criar termo" }).click();
    await expect(form.getByRole("alert")).toContainText("Informe o nome e o slug");

    await form.getByLabel("Nome").fill(`Zona ${run}`);
    for (const [type, region] of [["Tag", "Tags"], ["Tecnologia", "Tecnologias"], ["Fornecedor", "Fornecedores"]]) {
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
  await expect(page.getByRole("link", { name: termsTitle })).toHaveCount(0);
  await page.goto("/admin/terms");
  await expect(page.getByRole("alert").filter({ hasText: "Você não tem acesso" })).toBeVisible();
  await expect(page.getByRole("heading", { name: termsTitle })).toHaveCount(0);
});
