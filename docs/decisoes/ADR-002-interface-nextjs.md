# ADR-002: Interface em Next.js

**Situação:** em vigor, confirmada por D-02 no [plano](../plano-refatoracao.md#decisões). **Data:** 17/12/2026. Reúne o antigo ADR-007, que tratava da troca da interface antiga.

## Decisão

TypeScript, React, Next.js e Tailwind CSS, com Playwright para os fluxos de navegador. Os tipos da interface são gerados do contrato OpenAPI, não escritos à mão.

**Motivo:** as páginas públicas precisam aparecer em buscadores, o que pede renderização no servidor e metadados por página.

A interface antiga não foi migrada: as telas novas foram criadas do zero, a partir das necessidades do TESTALUME.

## Sessão

O servidor Next.js fica entre o navegador e a API:

- o navegador recebe só um cookie `HttpOnly`, `Secure` e `SameSite=Lax`, com um identificador sem significado;
- os tokens ficam no servidor e nunca chegam ao JavaScript da página;
- o navegador não chama a API diretamente, então ela não precisa de CORS. Se isso mudar, usar lista explícita de origens por ambiente, sem curinga.

## Regras para as telas

- Representar carregamento, vazio, erro de validação, sem permissão, não encontrado, conflito e indisponibilidade.
- Permitir uso por teclado, com foco visível, rótulos e contraste. Ferramenta automática não substitui teste manual.
- Rascunhos e áreas privadas não podem ser indexados. Endereço legível, metadados e sitemap das páginas públicas são de R-43.

## Alternativas rejeitadas

- Evoluir a interface antiga: manteria o acoplamento com livros e o token em `localStorage`.
- Chamar a API direto do navegador: exporia os tokens a scripts da página.
