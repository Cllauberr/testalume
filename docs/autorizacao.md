# Autorização

Papéis e permissões vigentes, conferidos em `backend/src/Testalume.Api/Modules/Authorization` e nos serviços em 30/12/2026. As regras pretendidas estão no [ADR-009](decisoes/ADR-009-autorizacao.md); onde o código difere, veja [Divergências](#divergências).

## Como a API decide

1. O token identifica usuário e sessão, e a sessão precisa estar ativa no banco.
2. O serviço consulta em quais módulos a pessoa tem a permissão, somando papéis e concessões individuais não revogadas. A concessão individual só conta enquanto a pessoa tiver `EditorialAdmin` ativo no mesmo módulo. Não há cache.
3. Quem tem papel administrativo e entrou sem segundo fator fica sem **nenhuma** permissão, nem as de seus outros papéis.
4. O serviço confere autoria, conflito e estado do recurso.

Respostas: `401` sem identidade válida; `404` para o que não existe ou não pode ser revelado; `403` para o que a pessoa pode ver, mas não alterar.

## Papéis

| Papel | Escopo | Como se obtém |
| --- | --- | --- |
| Visitante | Só leitura pública | Sem conta |
| `Member` | Global, sem nenhuma permissão hoje | Ao confirmar o e-mail |
| `Contributor` | Um módulo por concessão | Comando no servidor |
| `Reviewer` | Um módulo por concessão | Comando no servidor |
| `EditorialAdmin` | Um módulo por concessão | Comando no servidor |
| `PlatformAdmin` | Global | Comando no servidor |

Os papéis administrativos são `EditorialAdmin` e `PlatformAdmin`. Nenhum papel herda de outro.

## Permissões por papel

| Permissão | Contributor | Reviewer | EditorialAdmin | PlatformAdmin |
| --- | --- | --- | --- | --- |
| `resource.read.draft` | Sim | Sim | Sim | |
| `resource.create` | Sim | | | |
| `resource.edit.own` | Sim | | | |
| `resource.submit` | Sim | | | |
| `review.queue.read` | | Sim | Sim | |
| `review.request-changes` | | Sim | Individual | |
| `review.approve` | | Sim | Individual | |
| `review.reject` | | Sim | Individual | |
| `appeal.decide` | | Sim | Individual | |
| `report.resolve` | | Sim | Sim | |
| `taxonomy.manage` | | | Sim | |
| `resource.archive` | | | Sim | |
| `resource.emergency-block` | | | | Sim |

"Individual": não vem com o papel e precisa ser concedida à pessoa, em um módulo onde ela já seja `EditorialAdmin`. Como esse papel é administrativo, usá-la exige segundo fator.

## Regras por operação

| Operação | Além da permissão |
| --- | --- |
| Ler versão não pública | Autor com `resource.read.draft`; ou `review.queue.read`, desde que não seja `Draft` |
| Criar nova versão | Já ser autor de alguma versão, recurso `Active` e nenhuma versão aberta |
| Editar e enviar | Ser autor da versão, estado `Draft` e `ETag` atual. Enviar exige também recurso `Active` e fonte, se o conteúdo for externo |
| Associar termo à versão | O mesmo de criar ou editar a versão. Termo arquivado só é aceito se alguma versão do recurso já o usa, mesmo com o arquivamento simultâneo |
| Decidir revisão | Ver a fila do módulo, estado `InReview`, não ser autor, não ter enviado e não ter rejeitado antes a mesma submissão. Aprovar exige recurso `Active` e nenhuma versão publicada mais nova |
| Abrir apelação | Não exige permissão: basta ser autor da versão, ou quem a enviou no caso de rejeição, em até 30 dias |
| Decidir apelação | Não ser quem decidiu, quem apelou nem autor. Aceitar exige que não haja versão publicada mais nova |
| Avisar conteúdo incorreto | Não exige permissão: qualquer conta autenticada, em recurso público. Um aviso aberto por conta e recurso, e até 10 avisos por conta em 24 horas, encerrados ou não, mesmo com pedidos simultâneos |
| Ver e encerrar avisos | `report.resolve` no módulo do recurso; fora dele, o aviso responde `404`. Encerrar exige não ser autor de nenhuma versão do recurso nem quem avisou, e não altera o conteúdo. Nenhuma resposta identifica quem avisou |
| Arquivar e restaurar | Justificativa |
| Bloquear | Justificativa e referência do incidente. Desbloquear exige só a referência e volta à disponibilidade anterior |
| Ver categorias ocultas | `taxonomy.manage` |
| Editar categoria | `etag` atual em `If-Match`; a categoria-pai é do mesmo módulo e não forma ciclo, mesmo com edições simultâneas |
| Ver termos arquivados e criar termo | `taxonomy.manage` em qualquer módulo: tags, tecnologias e fornecedores são da plataforma toda |
| Editar, arquivar e reativar termo | O mesmo, com o `etag` atual em `If-Match`. O tipo não muda |

## Comandos administrativos

Executados em `backend/src/Testalume.Api`, por quem tem acesso ao servidor. A justificativa é obrigatória e tudo fica em `AdministrativeAuditEvents`.

```powershell
dotnet run -- admin grant-role <email> <papel> <módulo|global> "<justificativa>"
dotnet run -- admin revoke-role <email> <papel> <módulo|global> "<justificativa>"
dotnet run -- admin grant-permission <email> <permissão> <módulo> "<justificativa>"
dotnet run -- admin revoke-permission <email> <permissão> <módulo> "<justificativa>"
dotnet run -- admin reset-mfa <email> "<justificativa>"
```

- `Member` não pode ser concedido por comando. `PlatformAdmin` é sempre `global`; os demais exigem módulo.
- `grant-permission` e `revoke-permission` aceitam só as quatro permissões marcadas como "Individual". Conceder exige `EditorialAdmin` ativo no módulo; repetir uma concessão ativa não faz nada.
- Revogar `EditorialAdmin` revoga também as permissões individuais do módulo. Devolver o papel não as devolve.
- Concessões anteriores a esta regra, feitas a quem não é `EditorialAdmin`, não têm efeito. Conceder o papel as encerra e audita na mesma gravação; o que ainda for necessário precisa ser concedido de novo.
- Comandos simultâneos de papel ou permissão para a mesma pessoa rodam um de cada vez.
- O último `PlatformAdmin` não pode ser revogado, nem por comandos simultâneos em contas diferentes.

## Divergências

Regra e código discordam nos pontos abaixo. Nenhum lado foi escolhido aqui; a decisão está em [pendentes](decisoes/pendentes.md).

| Tema | Regra no ADR ou no contrato | Código hoje |
| --- | --- | --- |
| Concessão de papéis | `EditorialAdmin` concede em seus módulos; ninguém concede a si mesmo | Só por comando. O registro guarda o usuário do sistema operacional, então não há como impedir a autoconcessão |
| Redefinir segundo fator | Exige outro `PlatformAdmin` ou dupla verificação, sem desproteger o último | Uma pessoa com acesso ao servidor faz sozinha, inclusive para o último |
| Leitura por `EditorialAdmin` | Lê rascunhos do módulo | Só vê versões já enviadas |
| Permissão para ler submissão | O contrato cita `resource.read.draft` para revisores | O serviço exige `review.queue.read`. Hoje dá no mesmo, porque os papéis têm as duas |
| Arquivamento contestado durante bloqueio | Restaura só se não houver bloqueio | Aceitar a apelação deixa a volta a `Active` marcada para quando o bloqueio acabar |

Previstos e ainda inexistentes: escopo por recurso, atribuição de revisor, inspeção de rascunho em incidente, convite de coautor, consulta à auditoria pela API e permissões de `Member` (favoritos e coleções).
