# Arquitetura

Como o sistema é hoje, conferido no código em 29/12/2026. O que ainda não existe está marcado como **Plano**. Os motivos das escolhas estão em [decisões](decisoes/README.md).

## Visão geral

```mermaid
flowchart LR
    N[Navegador] -->|cookie de sessão| W["Interface Next.js<br/>frontend/"]
    W -->|HTTP e token de acesso| API

    subgraph API["API .NET 10: um processo"]
        ID["Identity<br/>contas, sessão, segundo fator"]
        AU["Authorization<br/>papéis e permissões"]
        CA["Catalog (núcleo)<br/>recursos, revisão, apelação"]
        TC["TestCases<br/>detalhes do caso de teste"]
        TC --> CA
        CA --> AU
        CA --> ID
        ID <--> AU
    end

    ID --> DB[("PostgreSQL")]
    AU --> DB
    CA --> DB
    ID -.->|e-mail simulado| F["arquivos em .local/emails"]
    C["contracts/<br/>OpenAPI"] -.->|gera os tipos| W
    C -.->|teste compara rotas e esquemas| API
```

## Onde fica cada coisa

| Pasta | Conteúdo |
| --- | --- |
| `backend/src/Testalume.Api/` | Projeto da API; contém `Modules`, `Infrastructure` e `Migrations` |
| `Modules/Identity` | Cadastro, confirmação de e-mail, senha, sessão e TOTP |
| `Modules/Authorization` | Papéis, permissões, concessões e comandos administrativos |
| `Modules/Catalog` | Núcleo comum a todo módulo de conteúdo: categorias, termos, versões, revisão, apelação, avisos, disponibilidade e leitura pública |
| `Modules/TestCases` | TestCase Library: só os detalhes do caso de teste |
| `Infrastructure/Api` | Erros, paginação, JSON estrito e limite de corpo |
| `Infrastructure/Persistence`, `Migrations/` | `TestalumeDbContext`, mapeamentos e migrations |
| `backend/tests/` | Testes unitários, de integração e de navegador |
| `frontend/` | Telas e sessão do navegador |
| `contracts/` | Contrato HTTP |

A API compila em um projeto, `Testalume.Api.csproj`, reunido aos testes em `backend/Testalume.sln`. Em desenvolvimento, os e-mails simulados ficam em `backend/src/Testalume.Api/.local/emails`. Os controllers chamam serviços, que usam o `DbContext` diretamente, sem camada de repositório.

Dependências permitidas, conferidas por `ArchitectureTests` no código compilado, inclusive dentro dos métodos:

- `Identity`, `Authorization` e os tipos direto na raiz de `Modules` usam só uns aos outros.
- `Catalog` e `Infrastructure` (com `Migrations`) usam os três acima e o próprio `Catalog`, nunca um módulo de conteúdo.
- Um módulo de conteúdo usa o núcleo, nunca outro módulo de conteúdo.

Um tipo fora de `Modules`, `Infrastructure` e `Migrations` faz o teste falhar; a exceção é `Program`. O teste não enxerga constantes (`const`) de outro módulo, porque o compilador copia o valor.

## Como criar um módulo de conteúdo

`Modules/TestCases` é o modelo. O núcleo não muda.

1. **Contrato:** acrescente a chave em `ModuleKey` e o esquema dos detalhes, com `kind` fixo, em `VersionDetails` (`oneOf` e `mapping`). Rode `npm run types`.
2. **Pasta `Modules/<Nome>`:** a entidade, derivada de `VersionDetails`; o DTO, derivado de `VersionDetailsDto`, com as validações e sem o campo `kind`; e a configuração do EF, com o nome da tabela.
3. **Registro:** uma classe derivada de `ContentModule<Entidade, Dto>`, com a chave, o `kind`, a conversão entre os dois e os textos que a busca deve achar. Em `Program.cs`, `AddSingleton<ContentModule, ...>()`.
4. **Migration:** `dotnet ef migrations add <Nome>`. Deve apenas criar a tabela do módulo.
5. **Testes e telas:** cubra as regras próprias. O fluxo comum já é coberto; `ContentModuleTests` o percorre com um módulo fictício.

Listas de objetos vão para uma coluna `jsonb` com conversor, como em `TestCaseDetailsConfiguration`: `ToJson` não funciona com uma tabela por módulo no EF Core 10.

## O que o CI roda

| Mudança | API | Interface | Navegador |
| --- | --- | --- | --- |
| `backend/`, `global.json` | sim | não | sim |
| `frontend/` | não | sim | sim |
| `contracts/`, `.github/` ou outro caminho | sim | sim | sim |
| Só `docs/` ou `README.md` | não | não | não |

A branch inteira é comparada com a `main`; na `main`, só o que o push trouxe. A regra está em `.github/scripts/partes-alteradas.sh`.

## Modelo de dados

- `CatalogResource`: módulo, categoria, disponibilidade e número da versão publicada.
- `ResourceVersion`: conteúdo comum e estado, com chave recurso + número. As fontes são JSON na mesma linha.
- `VersionDetails`: conteúdo próprio do módulo, um por versão e com a mesma chave. Cada módulo tem a sua tabela; hoje, só `TestCaseDetails`, com os passos em JSON.
- `TaxonomyTerm`: tag, tecnologia ou fornecedor, comum a todos os módulos, com slug único por tipo. Não se apaga, só se arquiva. Liga-se à versão pela tabela `VersionTerms`; renomear vale na hora em toda versão.
- `VersionContributor`: autores da versão, usados para detectar conflito de interesse.
- `Submission`, `ReviewEvent`, `Appeal` e `AvailabilityEvent`: envio, decisões, apelações e mudanças de disponibilidade.
- `ResourceReport`: aviso de conteúdo incorreto, ligado à versão publicada quando ele foi feito.

O banco reforça as regras mais sensíveis: uma versão aberta por recurso, categoria do mesmo módulo, uma apelação por decisão, um aviso aberto por conta e recurso. Triggers impedem alterar ou apagar `ReviewEvents`, `AvailabilityEvents` e `AdministrativeAuditEvents`.

Editar os detalhes ou os termos troca também a `Revision` da versão, que gera o `ETag`. Relações não existem ainda.

## Ciclo de publicação

1. O autor cria um rascunho e o edita. O `ETag` evita que uma edição apague outra.
2. Ao enviar, a versão é congelada e entra na fila do módulo.
3. Um revisor sem conflito aprova, rejeita ou pede alterações.
4. Aprovar troca, na mesma transação, a versão pública do recurso. A anterior continua no histórico.

O público vê só a versão publicada vigente de recurso `Active` em categoria publicável. Estados e regras: [ADR-008](decisoes/ADR-008-nucleo-compartilhado.md). Quem pode o quê: [autorização](autorizacao.md).

A busca pública exige todas as palavras digitadas, em qualquer ordem, no título, no resumo, no conteúdo do módulo ou no nome das tags, tecnologias e fornecedores, sem diferenciar acentos nem maiúsculas. Tem filtros de módulo, categoria, idioma e termos (tag, tecnologia e fornecedor). Com vários termos, o recurso precisa ter todos. O texto pesquisável de cada versão é gravado com o rascunho, já normalizado, em `VersionSearchTexts`, com índice de trigramas (`pg_trgm`). O nome dos termos é lido na hora, da coluna `SearchName`, que a API grava já normalizada ao criar ou renomear: o nome antigo deixa de achar assim que o novo é salvo.

## Conta e sessão

- O cadastro pede só o e-mail. A senha é definida na confirmação, para ninguém registrar a conta de outra pessoa com senha própria.
- Cadastro, login e recuperação não revelam se a conta existe.
- O token de acesso dura até 15 minutos. O de renovação é trocado a cada uso; repetir um já usado encerra a sessão, que dura no máximo 8 horas.
- A API confere a sessão no banco a cada requisição, então encerrar uma sessão vale na hora.
- Redefinir a senha encerra todas as sessões. Ativar o segundo fator encerra as demais e mantém a atual.
- Um código TOTP usado não vale de novo, nem os anteriores a ele. Os erros de senha e de segundo fator são contados pelo banco, e o bloqueio vale também para tentativas simultâneas.
- A chave TOTP fica cifrada no banco. Dos códigos de recuperação e tokens, só o hash.
- Rotas anônimas de identidade aceitam 20 chamadas por minuto por IP. Como a interface chama a API pelo servidor, seus usuários dividem esse limite.

## Limites atuais

- A API só inicia em `Development`, porque o e-mail é gravado em arquivo local.
- As sessões da interface ficam na memória de um processo: somem ao reiniciar e não são compartilhadas.
- Não há ambiente publicado, backup automático, teste de carga nem verificação automática de acessibilidade.
