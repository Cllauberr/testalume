import { defineConfig } from "@playwright/test";
import { randomBytes } from "node:crypto";

const database = process.env.TESTALUME_TEST_DATABASE_CONNECTIONSTRING;
const emailDirectory = process.env.TESTALUME_TEST_EMAIL_DIRECTORY;
if (!database || !/Database=testalume_e2e_[a-f0-9]{32}(?:;|$)/i.test(database)) {
  throw new Error("Use um banco temporário exclusivo com nome testalume_e2e_<32 hex>.");
}
if (!emailDirectory || !/testalume_e2e_[a-f0-9]{32}$/i.test(emailDirectory)) {
  throw new Error("Use um diretório de e-mails temporário exclusivo para o teste.");
}

export const apiEnvironment = {
  ASPNETCORE_ENVIRONMENT: "Development",
  ConnectionStrings__Testalume: database,
  Testalume__Jwt__SecurityKey: randomBytes(48).toString("base64"),
  Testalume__DevelopmentEmailDirectory: emailDirectory,
  RateLimiting__IdentityPerMinute: "1000",
  Web__BaseUrl: "http://localhost:3099",
};

export default defineConfig({
  testDir: "e2e",
  timeout: 120_000,
  expect: { timeout: 15_000 },
  reporter: "list",
  use: {
    baseURL: "http://localhost:3099",
    // Localmente usa o Edge já instalado; no CI, o Chromium do Playwright.
    channel: process.env.CI ? undefined : "msedge",
  },
  webServer: [
    {
      // O build restaura os pacotes, necessário em um clone limpo.
      command:
        "dotnet build Testalume.Api.csproj && dotnet ef database update --no-build --context TestalumeDbContext --project Testalume.Api.csproj && dotnet run --no-build --project Testalume.Api.csproj --no-launch-profile --urls http://localhost:5099",
      cwd: "../backend/src/Testalume.Api",
      url: "http://localhost:5099/swagger/v1/swagger.json",
      reuseExistingServer: false,
      env: apiEnvironment,
      timeout: 180_000,
    },
    {
      command: "npm run build && npm run start -- --port 3099",
      url: "http://localhost:3099/login",
      reuseExistingServer: false,
      env: { API_URL: "http://localhost:5099" },
      timeout: 180_000,
    },
  ],
});
