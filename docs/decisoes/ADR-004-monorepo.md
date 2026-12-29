# ADR-004: Um repositório, aplicações independentes

**Situação:** em vigor. **Data:** 17/12/2026. Faltam as pastas `backend/` e `frontend/` (R-05) e o CI por parte alterada (R-06).

## Decisão

API, interface, contrato e documentação ficam no mesmo repositório. Cada aplicação tem build, testes, segredos e publicação próprios.

**Motivo:** a equipe é pequena, e contrato e consumidor podem mudar no mesmo commit.

## Consequências

- Estar no mesmo repositório não autoriza uma aplicação a usar o código interno da outra.
- Mudança só na interface não deve reconstruir nem publicar a API. Mudança em `contracts/` testa as duas.
- Reconsiderar repositórios separados apenas se surgirem equipes, permissões ou ciclos de publicação realmente distintos.
