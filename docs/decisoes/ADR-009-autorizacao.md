# ADR-009: Autorização por papel, permissão e escopo

**Situação:** em vigor em parte. **Data:** 17/12/2026. O que vale hoje e o que diverge está em [autorização](../autorizacao.md).

## Decisão

Combinar papel, permissão explícita, módulo, estado do recurso e conflito de interesse. Papel global simples não cobre módulo nem autoria; lista de acesso por recurso geraria concessões demais.

- Contas usam ASP.NET Core Identity. Papéis e permissões ficam em tabelas próprias, única fonte da autorização.
- O token só identifica usuário e sessão. A API consulta as permissões a cada operação, sem cache.
- Tudo é negado por padrão. Nenhum papel herda de outro, e uma pessoa pode acumular papéis.
- Quem administra a plataforma não ganha, por isso, poder editorial.

## Regras editoriais

- Quem escreveu ou enviou uma versão não decide sobre ela, mesmo tendo outro papel.
- Pedir alterações exige comentário. Rejeitar, arquivar e bloquear exigem justificativa. Na aprovação, o comentário é opcional.
- Aprovar publica na hora; não há etapa separada de publicação.
- Cada rejeição ou arquivamento admite uma apelação, de autor ou coautor, em até 30 dias. Outra pessoa decide, sem conflito.
- Apelação aceita devolve a versão à revisão, com outro revisor, ou restaura o recurso. Nunca publica. Apelação negada mantém tudo como estava.
- Bloqueio emergencial é medida de segurança, não decisão editorial.
- Decisões e ações administrativas ficam em registro que não pode ser alterado, sem senhas, tokens nem dados pessoais desnecessários.

## Regras administrativas

- Ninguém concede a si mesmo papel, permissão ou escopo maior.
- `EditorialAdmin` pode conceder `Contributor` e `Reviewer` só em seus módulos. As demais concessões são de `PlatformAdmin`.
- `EditorialAdmin` só decide revisão ou apelação com permissão individual.
- Papéis administrativos exigem segundo fator por aplicativo (TOTP), com códigos de recuperação de uso único. SMS não é aceito.
- Redefinir o segundo fator de um administrador exige outro `PlatformAdmin` ou dupla verificação de emergência. O último `PlatformAdmin` não pode ser removido nem ficar desprotegido.
- `PlatformAdmin` não lê rascunhos. Exceção por incidente exige concessão a outro administrador, motivo, prazo e registro.

## Escolhas da primeira versão

- Concessões por comando no servidor, sem rota HTTP.
- Qualquer revisor do módulo atende a fila, sem atribuição individual.
- Coautores existem no modelo, mas ainda não podem ser convidados: falta um fluxo que não exponha e-mails.
