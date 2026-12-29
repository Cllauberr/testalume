# ADR-001: API e interface separadas

**Situação:** em vigor. **Data:** 17/12/2026. A divisão interna da API foi redefinida por D-03 no [plano](../plano-refatoracao.md#decisões).

## Decisão

Uma API ASP.NET Core e uma interface web independentes, ligadas só por REST/JSON descrito em OpenAPI.

- **API:** é a autoridade sobre regras, validação, autorização, persistência e histórico.
- **Interface:** cuida de apresentação, navegação e acessibilidade. Pode validar para ajudar o usuário, mas isso não garante nada.
- A API é um monólito modular, com uma pasta por módulo. Não há microsserviços.

## Consequências

- A interface não acessa o banco nem usa as classes internas da API.
- Mudança incompatível no contrato precisa aparecer nos testes antes de chegar às telas.
- A proposta inicial de quatro projetos por camada foi descartada por D-03. O limite entre módulos será garantido por testes de arquitetura (R-12).
