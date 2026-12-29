# Contratos

[`testalume-api-v1.draft.yaml`](testalume-api-v1.draft.yaml) é a única fonte do contrato da API. Está implementado; "draft" indica que os esquemas ainda não tiveram revisão formal.

Para mudar o HTTP: altere este arquivo, depois a API, depois rode `npm run types` em `frontend/`. Um teste compara com o contrato as rotas, os parâmetros, os corpos e as respostas de sucesso da API, campo a campo; limites de tamanho e respostas de erro ainda não são comparados. O CI falha se os tipos da interface estiverem desatualizados.

```powershell
npx.cmd --yes @redocly/cli lint contracts\testalume-api-v1.draft.yaml
```

## Convenções para rotas novas

- Prefixo `/api/v1`. Mudança incompatível exige nova versão.
- Identificadores são textos opacos; o cliente não interpreta o formato. Datas em RFC 3339, UTC.
- Listas usam `page` e `pageSize` e informam `hasNext`, sem total, para evitar uma contagem cara. Valor fora do intervalo responde `400`, sem correção silenciosa.
- Filtros e ordenação são listas fechadas por rota; nunca nome de coluna.
- Mudança de estado editorial tem rota própria. Não aceitar do cliente estado, autoria, papel ou permissão.
- Erros seguem `ProblemDetails` (RFC 9457), com `code` e `traceId`, sem detalhe interno, dado pessoal ou conteúdo protegido.
- `400` para entrada inválida, `409` para conflito de estado, `412` e `428` para edição simultânea.
- Respostas públicas não trazem nome, e-mail nem identificador de autores.
- Entidades internas da API não são publicadas como contrato.
