# Decisões

Cada ADR registra uma escolha, o motivo e o que ela impede. As decisões D-01 a D-04, mais recentes, ficam [no fim desta página](#decisões-de-29122026) e prevalecem em caso de conflito. O que ainda falta decidir está em [pendentes](pendentes.md).

| ADR | Decisão | Situação em 29/12/2026 |
| --- | --- | --- |
| [001](ADR-001-separacao-api-interface.md) | API e interface separadas, ligadas por contrato HTTP | Em vigor; divisão interna definida por D-03 |
| [002](ADR-002-interface-nextjs.md) | Interface em Next.js, que guarda a sessão no servidor | Em vigor; confirmada por D-02. Inclui o antigo ADR-007 |
| [003](ADR-003-nome-testalume.md) | Nome TESTALUME | Provisória; ver D-04 |
| [004](ADR-004-monorepo.md) | Um repositório, aplicações independentes | Em vigor |
| [005](ADR-005-dotnet-10.md) | .NET 10 no MVP | Em vigor |
| [006](ADR-006-postgresql.md) | PostgreSQL como único banco | Em vigor |
| 007 | Unido ao ADR-002 | Encerrada |
| [008](ADR-008-nucleo-compartilhado.md) | Núcleo comum e detalhes por módulo | Em vigor |
| [009](ADR-009-autorizacao.md) | Papel, permissão e escopo por módulo | Em vigor em parte; ver divergências em [autorização](../autorizacao.md#divergências) |

Um ADR novo recebe o próximo número livre. Quando uma decisão mudar, atualize a situação aqui e no próprio arquivo.

## Decisões de 29/12/2026

| ID | Escolha |
| --- | --- |
| D-01 | Remover o código do catálogo de livros, guardado na tag `catalogo-livros-final` |
| D-02 | Manter a interface em Next.js: já funciona, e as páginas públicas precisam aparecer em buscadores |
| D-03 | Dividir o backend em pastas por módulo, com testes de arquitetura, em vez de quatro projetos por camada. Reavaliar após o MVP |
| D-04 | Renomear o repositório para `testalume`, já feito. O nome segue provisório até a consulta de marca e domínio |
