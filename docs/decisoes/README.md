# Decisões

Cada ADR registra uma escolha, o motivo e o que ela impede. As decisões D-01 a D-04, mais recentes, ficam no [plano](../plano-refatoracao.md#decisões) e prevalecem em caso de conflito. O que ainda falta decidir está em [pendentes](pendentes.md).

| ADR | Decisão | Situação em 29/12/2026 |
| --- | --- | --- |
| [001](ADR-001-separacao-api-interface.md) | API e interface separadas, ligadas por contrato HTTP | Em vigor; divisão interna definida por D-03 |
| [002](ADR-002-interface-nextjs.md) | Interface em Next.js, que guarda a sessão no servidor | Em vigor; confirmada por D-02. Inclui o antigo ADR-007 |
| [003](ADR-003-nome-testalume.md) | Nome TESTALUME | Provisória; ver D-04 |
| [004](ADR-004-monorepo.md) | Um repositório, aplicações independentes | Em vigor; faltam R-05 e R-06 |
| [005](ADR-005-dotnet-10.md) | .NET 10 no MVP | Em vigor |
| [006](ADR-006-postgresql.md) | PostgreSQL como único banco | Em vigor |
| 007 | Unido ao ADR-002 | Encerrada |
| [008](ADR-008-nucleo-compartilhado.md) | Núcleo comum e detalhes por módulo | Em vigor em parte; falta R-11 |
| [009](ADR-009-autorizacao.md) | Papel, permissão e escopo por módulo | Em vigor em parte; ver divergências em [autorização](../autorizacao.md#divergências) |

Um ADR novo recebe o próximo número livre. Quando uma decisão mudar, atualize a situação aqui e no próprio arquivo.
