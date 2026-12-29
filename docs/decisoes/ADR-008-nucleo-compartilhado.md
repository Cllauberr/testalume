# ADR-008: Núcleo compartilhado e detalhes por módulo

**Situação:** em vigor. **Data:** 17/12/2026; núcleo e caso de teste separados em 29/12/2026 (R-11), com o limite garantido por testes (R-12).

## Decisão

Todo recurso, de qualquer módulo, tem um registro comum, `CatalogResource`, com versões. O conteúdo próprio de cada módulo fica em uma estrutura tipada, ligada à versão.

| Alternativa | Por que não |
| --- | --- |
| Uma tabela única com os campos de todos os módulos | Dezenas de campos vazios e validação fraca |
| Modelos separados, sem núcleo | Repetiria autoria, publicação e busca em cada módulo |
| Relação por "módulo + identificador" | O banco não garantiria que o destino existe |
| Uma tabela de relação por par de módulos | Cresce a cada módulo novo |

## Regras do núcleo

- Estado da versão: `Draft`, `InReview`, `ChangesRequested`, `Rejected` ou `Published`.
- Disponibilidade do recurso, independente do estado: `Active`, `Archived` ou `EmergencyBlocked`.
- Versão enviada para revisão não muda mais. Corrigir cria outra versão, e a publicada continua no ar até a nova ser aprovada.
- No máximo uma versão aberta (`Draft` ou `InReview`) por recurso.
- Cada recurso tem uma categoria do próprio módulo. Categoria não publicável também tira seus recursos do catálogo público.
- Remoção normal é arquivamento. Exclusão física só por obrigação legal ou de privacidade.
- Conteúdo externo exige ao menos uma fonte para ser enviado. A API guarda o endereço da fonte, mas nunca o acessa.
- Conteúdo assistido por IA é identificado pelo autor e passa pela mesma revisão humana. Nada é publicado automaticamente.

## Para os próximos módulos

- O passo a passo está em [arquitetura](../arquitetura.md#como-criar-um-módulo-de-conteúdo).
- Cada módulo tem a própria tabela de detalhes, com a chave da versão. No HTTP, `details.kind` indica o formato e precisa corresponder ao módulo do recurso.
- Relações (R-23) apontam para registros `CatalogResource` nas duas pontas, com chave estrangeira e tipo definido.
- Conteúdo de módulo novo precisa de esquema próprio no contrato; não aceitar JSON livre para contornar isso.
- O produto cataloga conhecimento. Não executa casos, scripts, pipelines nem requisições a terceiros. Qualquer função executável exige análise de segurança própria.
- Schemas e arquivos enviados precisam de limite de tamanho e leitura segura. HTML e código são exibidos sem serem interpretados.
