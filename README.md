# TESTALUME

Plataforma de conhecimento para QA, com API em .NET 10 e interface em Next.js.

O repositório nasceu como uma API de catálogo de livros. Essa versão está
preservada na tag `catalogo-livros-final`: rode-a apenas localmente e com uma
chave JWT nova, pois a antiga está no histórico público.

## Tecnologias Utilizadas

- **.NET 10.0 (LTS)** - Framework principal
- **ASP.NET Core** - Para criação da API REST
- **Entity Framework Core** - ORM para acesso aos dados
- **JWT Bearer Authentication** - Sistema de autenticação
- **Swagger/OpenAPI** - Documentação automática da API
- **PostgreSQL** - Banco de dados
- **Next.js** - Interface TESTALUME

## Arquitetura

- **Modules** - Regras e endpoints de cada módulo: identidade, autorização e TestCase Library
- **Infrastructure** - Convenções da API e persistência
- **Migrations** - Migrations do PostgreSQL

## Funcionalidades

Identidade, autorização por módulo, categorias e TestCase Library com
rascunhos, revisão, publicação e apelações. A interface Next.js fica em
[`web`](web/README.md).

## Estrutura do Projeto

```
├── Modules/           # Módulos da plataforma
├── Infrastructure/    # Convenções da API e persistência
├── Migrations/        # Migrations do PostgreSQL
├── contracts/         # Contrato da API
├── tests/             # Testes de integração e unitários
└── web/               # Interface Next.js
```

## Configuração e Execução

### Pré-requisitos

- .NET 10.0 SDK instalado, Node.js 22 ou superior e PostgreSQL
- Editor de código (Visual Studio Code recomendado)

### Executando o Projeto

Configure um banco PostgreSQL **novo e exclusivo** e uma chave de assinatura.
Não armazene credenciais no repositório:

```powershell
dotnet user-secrets set "ConnectionStrings:Testalume" "<conexão PostgreSQL>"
dotnet user-secrets set "Testalume:Jwt:SecurityKey" "<chave aleatória, com pelo menos 32 bytes>"
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet ef database update --project .\api_rest.csproj --context TestalumeDbContext
dotnet run --project .\api_rest.csproj
```

O comando `dotnet ef` requer a ferramenta `dotnet-ef`. As migrations são
explícitas e **não** são aplicadas automaticamente ao iniciar a API. Não execute
esse comando em um banco existente sem analisar seu histórico de migrations e
verificar um backup.

Em outro terminal:

```powershell
Set-Location .\web
npm.cmd ci
npm.cmd run dev
```

A API atualmente só inicia em `Development`: os e-mails são
simulados em `.local\emails`. Hospedagem, e-mail real, privacidade e retenção
continuam pendentes antes de staging ou produção.

### Testes

Configure uma conexão administrativa local com permissão `CREATE DATABASE`. Os
testes criam e removem apenas bancos temporários de nome aleatório; o fluxo de
navegador requer dependências da web, `dotnet-ef` e Microsoft Edge:

```powershell
$env:TESTALUME_TEST_ADMIN_CONNECTIONSTRING = "<conexão administrativa PostgreSQL>"
dotnet test .\api_rest.sln --filter "Category!=Browser"
dotnet test .\tests\Testalume.IntegrationTests\Testalume.IntegrationTests.csproj --filter "Category=Browser"
```

A aplicação estará disponível em:

- HTTP: `http://localhost:5000`
- HTTPS: `https://localhost:5001`
- Swagger: `http://localhost:5000` com o perfil de execução padrão

## Desenvolvimento

O projeto está configurado para desenvolvimento com:

- Configurações de debug para Visual Studio Code
- Hot reload para desenvolvimento ágil
- Documentação automática via Swagger
- Logs estruturados para depuração

## Segurança

A API implementa medidas de segurança essenciais:

- Autenticação baseada em JWT
- Validação de entrada de dados
- Proteção contra acesso não autorizado
- Sessões revogáveis e segundo fator para papéis administrativos

## Contribuição

Este projeto serve como base de estudos e pode ser estendido com novas funcionalidades. A estrutura modular facilita a manutenção e evolução do código.

## Status do Projeto

Projeto em desenvolvimento ativo, com foco em demonstrar boas práticas de desenvolvimento de APIs REST utilizando .NET 10.
