# ADR-006: PostgreSQL como único banco

**Situação:** em vigor. **Data:** 17/12/2026. O catálogo antigo em SQLite foi removido por D-01, no [plano](../plano-refatoracao.md#decisões).

## Decisão

A API usa só PostgreSQL. A busca também começa nele; um serviço de busca separado só entra se medições mostrarem necessidade.

## Regras

- A conexão vem de `ConnectionStrings:Testalume`, fora do repositório: User Secrets no desenvolvimento e cofre do provedor nos demais ambientes. Sem a configuração, a API não inicia.
- Fora de `Development`, a conexão com o banco exige SSL.
- Migrations são aplicadas por comando, nunca ao iniciar a API.
- Livros, contas e senhas do SQLite antigo não são importados. O arquivo local é preservado. Reaproveitar algum conteúdo exigiria nova classificação, backup verificado e autorização explícita.
- Fazer e conferir um backup antes de migration destrutiva ou importação.
- Antes de haver ambiente compartilhado: backup automático e uma restauração testada.
