# TESTALUME

Plataforma de conhecimento para QA: casos de teste pesquisáveis, versionados e revisados por pessoas, com fonte verificável. A API é em .NET 10 com PostgreSQL e a interface, em Next.js. O projeto está em desenvolvimento e ainda só roda localmente.

O repositório nasceu como uma API de catálogo de livros. Essa versão e os documentos da fase inicial estão na tag `catalogo-livros-final`. Rode-a apenas localmente e com uma chave JWT nova, pois a antiga está no histórico público.

## Documentação

| Documento | Conteúdo |
| --- | --- |
| [Visão do produto](docs/visao-produto.md) | O que é, os dez módulos e os campos previstos |
| [Arquitetura](docs/arquitetura.md) | Como o sistema é hoje |
| [Autorização](docs/autorizacao.md) | Papéis, permissões e comandos administrativos |
| [Decisões](docs/decisoes/README.md) | Escolhas feitas e [pendentes](docs/decisoes/pendentes.md) |
| [Plano](docs/plano-refatoracao.md) | Situação e tarefas |
| [Contrato](contracts/README.md) | OpenAPI e convenções |
| [Interface](frontend/README.md) | Uso e limitações da interface |

## Como executar

Requer .NET 10 SDK, a ferramenta `dotnet-ef`, Node.js 22 ou superior e PostgreSQL.

Configure um banco PostgreSQL **novo e exclusivo** e uma chave de assinatura. Não armazene credenciais no repositório:

```powershell
Set-Location .\backend\src\Testalume.Api
dotnet user-secrets set "ConnectionStrings:Testalume" "<conexão PostgreSQL>"
dotnet user-secrets set "Testalume:Jwt:SecurityKey" "<chave aleatória, com pelo menos 32 bytes>"
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet ef database update --context TestalumeDbContext
dotnet run
```

As migrations **não** são aplicadas ao iniciar a API. Não execute `database update` em um banco existente sem analisar o histórico de migrations e verificar um backup.

Em outro terminal, a partir da raiz:

```powershell
Set-Location .\frontend
npm.cmd ci
npm.cmd run dev
```

- Interface: `http://localhost:3000`
- API e Swagger: `http://localhost:5000` ou `https://localhost:5001`
- E-mails simulados: `backend\src\Testalume.Api\.local\emails`, pasta ignorada pelo Git

A conta nova só tem leitura. Para criar ou revisar conteúdo, conceda um papel com os [comandos administrativos](docs/autorizacao.md#comandos-administrativos).

### Testes

Configure uma conexão administrativa local com permissão `CREATE DATABASE`. Os testes criam e removem apenas bancos temporários de nome aleatório. O fluxo de navegador requer as dependências de `frontend/`, `dotnet-ef` e Microsoft Edge. A partir da raiz:

```powershell
$env:TESTALUME_TEST_ADMIN_CONNECTIONSTRING = "<conexão administrativa PostgreSQL>"
dotnet test .\backend\Testalume.sln --filter "Category!=Browser"
dotnet test .\backend\tests\Testalume.IntegrationTests\Testalume.IntegrationTests.csproj --filter "Category=Browser"
```
