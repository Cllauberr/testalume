# Plano de refatoração do TESTALUME

Atualizado em 29/12/2026. Este é o ponto de partida: diz o que existe, o que sai, o que falta e em que ordem.

## Objetivo

Transformar o antigo catálogo de livros em uma plataforma de conhecimento para QA: pesquisável, versionada, com fonte verificável e recursos ligados entre si. São dez módulos previstos. O MVP tem três: **TestCase Library**, **Error Atlas** e **SchemaVault**.

O diferencial não é ter dez catálogos, e sim conectá-los: um erro aponta para o schema, que aponta para os casos de teste.

## Situação atual

| Parte | Linhas | Situação |
| --- | --- | --- |
| API (`backend/src/Testalume.Api`) | cerca de 3.500, mais as migrations | Identidade, autorização, TestCase Library, moderação e apelação |
| Testes da API (`backend/tests`) | cerca de 1.900 | Unidade, integração com PostgreSQL e comparação com o contrato |
| Interface (`frontend/src`) | cerca de 3.300 | Next.js, com fluxo de publicação testado no navegador |

O código antigo (livros) foi removido em R-03 e continua acessível pela tag `catalogo-livros-final`. O CI roda só as partes alteradas.

## O que aproveitar do código antigo

Nenhuma classe precisa ser levada. O que tinha valor era conceito, e quase tudo já foi refeito melhor.

| Antigo | Decisão | No lugar |
| --- | --- | --- |
| `CategoryController`, serviço e repositório | Remover | `Modules/Catalog/CategoryService`, com hierarquia, slug e permissão |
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
| Tags, tecnologias e fornecedores | Tags e tecnologias só na API, sem filtro | R-21a a R-21f, R-22 |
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
| R-04 | Enxugar a documentação | R-03 | Documentos atuais, sem repetição nem link quebrado | F |
| R-05 | Mover para `backend/` e `frontend/` | R-03 | Só movimentação e ajuste de caminhos; CI verde | F |
| R-06 | Separar o CI por parte alterada | R-05 | Mudança só na interface não roda a suíte da API; mudança em `contracts/` roda as duas | F |

Remover antes de mover evita mover o que será apagado. O arquivo `api-rest.db` local não entra em nenhuma tarefa: não apagar.

### Correções da revisão da etapa 1

Encontradas na revisão de R-02. Entram logo após R-03, antes de mover pastas. Nenhuma pode ficar aberta quando houver ambiente compartilhado.

| ID | Tarefa | Depende | Pronto quando | |
| --- | --- | --- | --- | --- |
| R-07 | Impedir reuso do código do segundo fator | R-03 | Só seis dígitos são aceitos, e um código usado é recusado em qualquer formato e em paralelo | F |
| R-08 | Fazer o bloqueio por tentativas valer em paralelo | R-03 | Após tentativas erradas simultâneas acima do limite, a senha certa é recusada | F |
| R-09 | Impedir que uma apelação antiga rebaixe o conteúdo público | R-03 | Responde 409 quando já há versão publicada mais nova | F |
| R-13 | Entradas inválidas e acesso: `null` em `sources`, caractere nulo e recurso em categoria oculta | R-03 | 400 nos dois primeiros; 404 no último. Também: conexão vazia impede a inicialização e o 405 não sai como `internal_error` | F |
| R-14 | Controle de edição simultânea em categorias | R-11 | A segunda gravação concorrente recebe 412 | F |
| R-15 | Permissão individual: comando para revogar e concessão só a `EditorialAdmin` do módulo | R-04 | Revoga e audita; conta sem o papel é recusada, e perder o papel encerra a permissão. Também: redefinir a senha sempre desbloqueia a conta, mesmo com erro simultâneo, e conta bloqueada não recebe "código inválido" | F |
| R-16 | Contrato: campos opcionais que podem vir `null`, com teste que compare os esquemas | R-03 | O teste falha se API e contrato divergirem | F |
| R-17 | Limite de uso por usuário e sessões da interface fora da memória | MVP | Decidir junto com a hospedagem | P |
| R-18 | Conceder `EditorialAdmin` encerra permissões individuais antigas do módulo; completar em `contracts/README.md` a lista do que não é comparado | R-11 | Uma concessão antiga não volta a valer com o papel novo | F |
| R-19 | Impedir que duas revogações simultâneas removam os dois últimos `PlatformAdmin` | R-18 | Com dois `revoke-role` ao mesmo tempo, um é recusado e sempre resta um administrador | F |
| R-20 | Ajustes da revisão de R-11 e R-14: o teste de arquitetura trata a raiz `Testalume.Modules` como núcleo e recusa namespace desconhecido; o Swagger deixa de proibir campos em `VersionDetailsDto`; testar ETag malformado e ciclo de três categorias | R-12, R-14 | Violação plantada na raiz falha; um validador estrito aceita `details` válido no Swagger. Fazer antes de R-31 | F |
| R-28 | Recusar valores fora da lista nos campos de opção fixa | R-21a | Valor combinado (`"Tag, Technology"`), numérico ou vazio dá 400 no corpo e na consulta, em todos os campos desse tipo; criação simultânea de termo com o mesmo slug tem teste | F |

### Etapa 2: arrumar o núcleo

| ID | Tarefa | Depende | Pronto quando | |
| --- | --- | --- | --- | --- |
| R-10 | Trocar `api_rest.*` por `Testalume.*` e alinhar arquivos e classes | R-05 | Contrato HTTP idêntico; o EF não detecta mudança de modelo | F |
| R-11 | Separar `Catalog` (recurso, versão, revisão, apelação) de `TestCases` (prioridade, pré-condições, passos) | R-10 | Um módulo novo não altera o núcleo; a migration preserva os dados, testada em banco temporário | F |
| R-12 | Criar testes de arquitetura | R-11 | O teste falha se o núcleo depender de um módulo | F |

R-11 vem antes de qualquer módulo novo: depois dele, a correção fica mais cara a cada módulo.

### Etapa 3: completar a base

| ID | Tarefa | Depende | Pronto quando | |
| --- | --- | --- | --- | --- |
| R-21a | Contrato e API de termos em `/api/v1/terms`: listar, criar, editar e arquivar, com migration | R-12 | Lista pública só com ativos e filtro por tipo; incluir arquivados sem login dá 401 e sem `taxonomy.manage` dá 403; slug repetido no tipo dá 409; editar sem `If-Match` dá 428; de duas edições simultâneas, uma recebe 412; `MigrationTests` passa | F |
| R-21b | Contrato e API: `termIds` no conteúdo da versão; nomes dos termos na versão, na revisão e no recurso público. A tela atual só preserva os termos ao salvar | R-21a | Termo inexistente, repetido ou acima de 20 dá 400; arquivado só é aceito se alguma versão do recurso já o usa; mudar termos troca o `ETag`; versão enviada não muda (409); o público vê os termos antigos até a aprovação; salvar pela tela não apaga termos | F |
| R-21c | Contrato e API: filtro `termId` em `GET /resources` | R-21b | Dois termos trazem só quem tem ambos; termo só em rascunho, em revisão, em versão antiga, em recurso arquivado ou bloqueado ou em categoria oculta não traz o item; termo desconhecido dá página vazia; mais de 5 ou ID inválido dá 400 | P |
| R-21d | Tela de administração de termos | R-21a | No navegador: criar, renomear e arquivar; edição com `ETag` antigo mostra o aviso de recarregar; conta sem permissão não acessa | P |
| R-21e | Tela: escolher termos no rascunho e mostrá-los na revisão e na página pública | R-21b, R-21d | Teste de navegador vai do rascunho com tag e tecnologia à página pública; termo arquivado já usado aparece e não se perde ao salvar | P |
| R-21f | Tela: filtrar o catálogo por tag e tecnologia | R-21c, R-21e | O filtro fica na URL, combina com a busca e se mantém ao paginar; teste de navegador cobre resultado e lista vazia | P |
| R-22 | Fornecedores | R-21c | Idem | P |
| R-23 | Relações com tipo e justificativa | R-12 | Ligar dois recursos e navegar entre eles; item não publicado não vaza | P |
| R-24 | Busca em título, resumo, conteúdo, tag e tecnologia | R-21c | Filtros combinados e índice conferido no plano de consulta | P |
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

- A chave JWT antiga está no histórico público e não pode ser reutilizada. O login que a usava saiu em R-03.
- As senhas padrão antigas também estão no histórico e não podem ser reutilizadas.
- A versão da tag R-01 só deve rodar localmente e com chave nova.

## Documentação

| Onde | Conteúdo |
| --- | --- |
| `README.md` | O que é, como rodar e como testar |
| `docs/visao-produto.md` | A ideia e os dez módulos |
| `docs/arquitetura.md` | Como o sistema é hoje |
| `docs/autorizacao.md` | Papéis e permissões vigentes |
| `docs/decisoes/` | ADRs e decisões pendentes |
| `contracts/*.yaml` | Única fonte do contrato |

Os documentos da fase inicial continuam acessíveis pela tag `catalogo-livros-final`.

## Riscos

| Risco | Resposta |
| --- | --- |
| Perder dados do banco local `testalume`: a migration `IdentityAndAuthorization` apaga tabelas do catálogo antigo, e `VersionDetailsPerModule` move os detalhes do caso de teste | Backup antes de aplicar; ensaio em banco temporário |
| Apagar uma decisão junto com documento antigo | Conferência em R-04; histórico preservado na tag |
| Misturar mudança de lugar com mudança de comportamento | R-05 e R-10 não alteram comportamento |
