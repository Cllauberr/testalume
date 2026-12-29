# Plano de refatoração do TESTALUME

Atualizado em 29/12/2026. Este é o ponto de partida: diz o que existe, o que sai, o que falta e em que ordem. Onde divergir de `docs/QA-Atlas`, vale este plano.

## Objetivo

Transformar o antigo catálogo de livros em uma plataforma de conhecimento para QA: pesquisável, versionada, com fonte verificável e recursos ligados entre si. São dez módulos previstos. O MVP tem três: **TestCase Library**, **Error Atlas** e **SchemaVault**.

O diferencial não é ter dez catálogos, e sim conectá-los: um erro aponta para o schema, que aponta para os casos de teste.

## Situação atual

| Parte | Linhas | Situação |
| --- | --- | --- |
| Código novo (`Modules/`, `Infrastructure/Api/`) | cerca de 3.000 | Identidade, autorização, TestCase Library, moderação e apelação |
| Interface nova (`web/src`) | cerca de 3.300 | Next.js, com fluxo de publicação testado no navegador |
| Código antigo (livros) | cerca de 1.200, mais 680 de migrations | Funciona isolado, com banco e login próprios |

O CI passou no commit `d586681`. Nenhum arquivo de `Modules/` ou `Infrastructure/Api/` usa o código antigo. Os dois só se encontram em `Program.cs`, em `ApiSetup.cs` e nos testes.

## O que aproveitar do código antigo

Nenhuma classe precisa ser levada. O que tinha valor era conceito, e quase tudo já foi refeito melhor.

| Antigo | Decisão | No lugar |
| --- | --- | --- |
| `CategoryController`, serviço e repositório | Remover | `Modules/Library/CategoryService`, com hierarquia, slug e permissão |
| `ProductController`, `Product`, `EUnitOfBook` | Remover | `CatalogResource` e detalhes por módulo; um livro não equivale a um caso de teste |
| `Author` | Remover | `VersionContributor`; fornecedores virão em R-22 |
| `AuthenticationController`, `User`, `CryptoFunctions`, `PasswordHasher` | Remover | `Modules/Identity`, com sessão, MFA e confirmação de e-mail |
| `BaseRepository`, `UnitOfWork`, `*Response` | Remover | O `DbContext` já cumpre esse papel |
| `ApiMapper`, `EnumExtensions`, `ModelStateExtension` | Remover | `ContentMapper` e `ProblemDetails` |
| `LegacyUserBootstrap`, migrations SQLite, `LegacyApiTests`, `CoexistenceTests` | Remover | Só existem por causa do código antigo |
| Busca por nome | Manter a ideia | `PublicCatalogService`, a evoluir em R-24 |
| `Program.cs`, Swagger, `ApiSetup.cs` | Adaptar | Ficam menores sem os dois modos |

Favoritos, avaliações, editora e capa aparecem nos documentos iniciais como hipótese, mas nunca existiram neste código.

As rotas `/api/authentication`, `/api/category` e `/api/product` deixam de existir. Quem ainda precisar delas deve usar a versão marcada em R-01.

## Diferenças entre a ideia e o código

| Ideia | Hoje | Tarefa |
| --- | --- | --- |
| Núcleo comum e detalhes próprios por módulo (ADR-008) | `ResourceVersion` guarda prioridade, pré-condições e passos: o núcleo está preso ao caso de teste | R-11 |
| `backend/` e `frontend/` independentes | API na raiz, com a interface dentro | R-05 |
| CI separado por parte | Tudo roda em qualquer mudança | R-06 |
| Testes de arquitetura | Não existem | R-12 |
| Tags, tecnologias e fornecedores | Só categorias | R-21, R-22 |
| Relações entre recursos | Não existem | R-23 |
| Busca por título, descrição, código, tag e tecnologia | Só título e resumo | R-24 |
| Data de verificação e nível de confiança | Só fontes, com data de acesso | R-25 |
| Avisar conteúdo errado ou desatualizado | Não existe | R-26 |
| Error Atlas e SchemaVault | Não existem | R-31, R-41 |
| Objetivo, tipo e risco do caso de teste | Não existem | R-27 |

## Decisões

| ID | Decisão | Recomendação | Situação |
| --- | --- | --- | --- |
| D-01 | O que fazer com o código antigo | Marcar a versão com uma tag e remover | Aprovada em 29/12/2026 |
| D-02 | Interface | Manter Next.js: já funciona, e as páginas públicas precisam aparecer em buscadores | Aprovada em 29/12/2026 |
| D-03 | Divisão do backend | Um projeto com pastas por módulo e testes de arquitetura, em vez de quatro projetos por camada. O código ainda é pequeno; reavaliar após o MVP | Aprovada em 29/12/2026 |
| D-04 | Renomear repositório e pasta para `testalume` | Repositório já renomeado; a pasta local pode mudar quando for conveniente. O nome segue provisório até a consulta de marca e domínio | Repositório feito |

## Tarefas

Cada tarefa é uma branch pequena. **P** pendente, **A** em andamento, **F** feita.

### Etapa 1: ficar só com o novo

| ID | Tarefa | Depende | Pronto quando | |
| --- | --- | --- | --- | --- |
| R-01 | Criar a tag `catalogo-livros-final` em `d586681` e enviá-la | D-01 | O catálogo sobe a partir da tag | F |
| R-02 | Levar a integração atual para a `main` | R-01 | Revisada, `main` com CI verde | F |
| R-03 | Remover o código antigo, o SQLite e a opção `Testalume:Enabled` | R-02 | Sem classe, pacote, configuração ou teste antigo; testes novos passam; `Testalume.IntegrationTests` incluído na solução | F |
| R-04 | Enxugar a documentação | R-03 | Ver "Documentação" | P |
| R-05 | Mover para `backend/` e `frontend/` | R-03 | Só movimentação e ajuste de caminhos; CI verde | P |
| R-06 | Separar o CI por parte alterada | R-05 | Mudança só na interface não roda a suíte da API; mudança em `contracts/` roda as duas | P |

Remover antes de mover evita mover o que será apagado. O arquivo `api-rest.db` local não entra em nenhuma tarefa: não apagar.

### Correções da revisão da etapa 1

Encontradas na revisão de R-02. Entram logo após R-03, antes de mover pastas. Nenhuma pode ficar aberta quando houver ambiente compartilhado.

| ID | Tarefa | Depende | Pronto quando | |
| --- | --- | --- | --- | --- |
| R-07 | Impedir reuso do código do segundo fator | R-03 | Só seis dígitos são aceitos, e um código usado é recusado em qualquer formato e em paralelo | A |
| R-08 | Fazer o bloqueio por tentativas valer em paralelo | R-03 | Após tentativas erradas simultâneas acima do limite, a senha certa é recusada | A |
| R-09 | Impedir que uma apelação antiga rebaixe o conteúdo público | R-03 | Responde 409 quando já há versão publicada mais nova | A |
| R-13 | Entradas inválidas e acesso: `null` em `sources`, caractere nulo e recurso em categoria oculta | R-03 | 400 nos dois primeiros; 404 no último. Também: conexão vazia impede a inicialização e o 405 não sai como `internal_error` | A |
| R-14 | Controle de edição simultânea em categorias | R-11 | A segunda gravação concorrente recebe 412 | P |
| R-15 | Comando para revogar permissão individual | R-03 | Revoga e registra na auditoria | P |
| R-16 | Contrato: campos opcionais que podem vir `null`, com teste que compare os esquemas | R-03 | O teste falha se API e contrato divergirem | P |
| R-17 | Limite de uso por usuário e sessões da interface fora da memória | MVP | Decidir junto com a hospedagem | P |

### Etapa 2: arrumar o núcleo

| ID | Tarefa | Depende | Pronto quando | |
| --- | --- | --- | --- | --- |
| R-10 | Trocar `api_rest.*` por `Testalume.*` e alinhar arquivos e classes | R-05 | Contrato HTTP idêntico; o EF não detecta mudança de modelo | P |
| R-11 | Separar `Catalog` (recurso, versão, revisão, apelação) de `TestCases` (prioridade, pré-condições, passos) | R-10 | Um módulo novo não altera o núcleo; a migration preserva os dados, testada em banco temporário | P |
| R-12 | Criar testes de arquitetura | R-11 | O teste falha se o núcleo depender de um módulo | P |

R-11 vem antes de qualquer módulo novo: depois dele, a correção fica mais cara a cada módulo.

### Etapa 3: completar a base

| ID | Tarefa | Depende | Pronto quando | |
| --- | --- | --- | --- | --- |
| R-21 | Tags e tecnologias controladas | R-12 | Administrar, associar e filtrar | P |
| R-22 | Fornecedores | R-21 | Idem | P |
| R-23 | Relações com tipo e justificativa | R-12 | Ligar dois recursos e navegar entre eles; item não publicado não vaza | P |
| R-24 | Busca em título, resumo, conteúdo, tag e tecnologia | R-21 | Filtros combinados e índice conferido no plano de consulta | P |
| R-25 | Data de verificação e nível de confiança | R-12 | Visível na página; conteúdo vencido sinalizado | P |
| R-26 | Avisar conteúdo incorreto | R-12 | O aviso chega à moderação, com limite de envio | P |
| R-27 | Completar os campos do caso de teste | R-11 | Objetivo, tipo e risco no contrato, na API e na tela | P |

### Etapa 4: terminar o MVP

| ID | Tarefa | Depende | Pronto quando | |
| --- | --- | --- | --- | --- |
| R-31 | Error Atlas: contrato e API | R-23, R-24 | Causa provável separada de confirmada; mesmo fluxo de revisão | P |
| R-32 | Error Atlas: telas | R-31 | Fluxo completo no navegador | P |
| R-41 | SchemaVault: contrato e API | R-23, R-24 | JSON Schema e OpenAPI com limite de tamanho; referência externa nunca é buscada | P |
| R-42 | SchemaVault: telas | R-41 | Fluxo completo no navegador | P |
| R-43 | Páginas públicas | R-32, R-42 | Endereço legível, metadados e verificação de acessibilidade | P |

### Depois do MVP

- **Publicar na internet** depende de decisões suas: hospedagem, custo, e-mail real, prazos de retenção, backup e marca. Hoje a API só inicia em desenvolvimento, porque o e-mail é simulado.
- **Fase 2:** DataForge, Webhook Atlas e Sandbox Hunter.
- **Fase 3:** BrowserMatrix, Pipeline Recipes, A11y Atlas e Integration Map.

## Segurança

- A chave JWT antiga está no histórico público. R-03 remove o login que a usa. Até lá, qualquer lugar que rode a API antiga precisa de chave nova.
- As senhas padrão antigas também estão no histórico e não podem ser reutilizadas.
- A versão da tag R-01 só deve rodar localmente e com chave nova.

## Documentação

`docs/QA-Atlas` tem cerca de 200 KB e partes vencidas: `pending-decisions.md`, por exemplo, ainda descreve React 17 e a chave no arquivo de configuração. R-04 deixa:

| Fica | Conteúdo |
| --- | --- |
| `README.md` | O que é, como rodar e como testar |
| `docs/plano-refatoracao.md` | Este plano |
| `docs/arquitetura.md` | Como o sistema é hoje, com um diagrama |
| `docs/decisoes/` | Os ADRs, com ADR-002 e ADR-007 unidos |
| `docs/autorizacao.md` | Papéis e permissões vigentes |
| `contracts/*.yaml` | Única fonte do contrato; `Contrato-REST-OpenAPI.md` sai |

Inventários, propostas e estratégias da fase inicial saem da pasta e continuam acessíveis pela tag. Antes de remover cada um, conferir se há decisão válida que só exista nele.

## Riscos

| Risco | Resposta |
| --- | --- |
| Perder dados do banco local `testalume`: a migration `IdentityAndAuthorization` apaga tabelas do catálogo antigo, e R-11 muda o modelo | Backup antes de aplicar; ensaio em banco temporário |
| Apagar uma decisão junto com documento antigo | Conferência em R-04; histórico preservado na tag |
| Misturar mudança de lugar com mudança de comportamento | R-05 e R-10 não alteram comportamento |
