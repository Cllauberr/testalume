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
        LI["Library<br/>recursos, revisão, apelação"]
        LI --> AU
        LI --> ID
        ID <--> AU
    end

    ID --> DB[("PostgreSQL")]
    AU --> DB
    LI --> DB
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
| `Modules/Library` | TestCase Library: categorias, versões, revisão, apelação, disponibilidade e leitura pública |
| `Infrastructure/Api` | Erros, paginação, JSON estrito e limite de corpo |
| `Infrastructure/Persistence`, `Migrations/` | `TestalumeDbContext`, mapeamentos e migrations |
| `backend/tests/` | Testes unitários, de integração e de navegador |
| `frontend/` | Telas e sessão do navegador |
| `contracts/` | Contrato HTTP |

A API compila em um projeto, `Testalume.Api.csproj`, reunido aos testes em `backend/Testalume.sln`. Em desenvolvimento, os e-mails simulados ficam em `backend/src/Testalume.Api/.local/emails`. Os controllers chamam serviços, que usam o `DbContext` diretamente, sem camada de repositório.

**Plano:** nomes `Testalume.*` (R-10) e testes que impeçam o núcleo de depender de um módulo (R-12).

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
- `ResourceVersion`: conteúdo e estado, com chave recurso + número. Passos e fontes são JSON na mesma linha.
- `VersionContributor`: autores da versão, usados para detectar conflito de interesse.
- `Submission`, `ReviewEvent`, `Appeal` e `AvailabilityEvent`: envio, decisões, apelações e mudanças de disponibilidade.

O banco reforça as regras mais sensíveis: uma versão aberta por recurso, categoria do mesmo módulo, uma apelação por decisão. Triggers impedem alterar ou apagar `ReviewEvents`, `AvailabilityEvents` e `AdministrativeAuditEvents`.

Hoje `ResourceVersion` guarda prioridade, pré-condições e passos, que são próprios do caso de teste. **Plano:** separar núcleo e módulo (R-11) antes de criar Error Atlas e SchemaVault. Tags, tecnologias, fornecedores e relações também não existem ainda (R-21 a R-23).

## Ciclo de publicação

1. O autor cria um rascunho e o edita. O `ETag` evita que uma edição apague outra.
2. Ao enviar, a versão é congelada e entra na fila do módulo.
3. Um revisor sem conflito aprova, rejeita ou pede alterações.
4. Aprovar troca, na mesma transação, a versão pública do recurso. A anterior continua no histórico.

O público vê só a versão publicada vigente de recurso `Active` em categoria publicável. Estados e regras: [ADR-008](decisoes/ADR-008-nucleo-compartilhado.md). Quem pode o quê: [autorização](autorizacao.md).

A busca pública procura o texto no título e no resumo, com filtros de módulo, categoria e idioma. **Plano:** ampliar em R-24.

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
- As sessões da interface ficam na memória de um processo: somem ao reiniciar e não são compartilhadas (R-17).
- Não há ambiente publicado, backup automático, teste de carga nem verificação automática de acessibilidade.
