# Visão do produto

TESTALUME é uma plataforma para encontrar, entender, conferir e reutilizar conhecimento de QA. Hoje esse conhecimento está espalhado em documentações, fóruns, planilhas e conversas, muitas vezes sem origem, versão ou data.

**Diferencial:** os recursos se conectam. Um evento de pagamento recusado leva ao schema do payload, que leva aos casos de teste, que levam aos dados sintéticos e aos erros comuns. Cada item mostra de onde veio e quando foi conferido.

**O que não é:** ferramenta de gestão ou execução de testes, proxy para chamar APIs de terceiros, depósito de credenciais ou dados reais, nem gerador que publica sem revisão humana.

## Os dez módulos

| Módulo | Para que serve | Fase |
| --- | --- | --- |
| TestCase Library | Casos de teste reutilizáveis, fora de uma execução específica | MVP, já existe |
| Error Atlas | Erros técnicos e caminhos de diagnóstico | MVP |
| SchemaVault | Contratos e estruturas de dados para integrações e testes | MVP |
| DataForge | Receitas de dados sintéticos | 2 |
| Webhook Atlas | Eventos e contratos de comunicação assíncrona | 2 |
| Sandbox Hunter | Ambientes de teste mantidos por fornecedores | 2 |
| BrowserMatrix | Suporte de recursos web por navegador, versão e plataforma | 3 |
| Pipeline Recipes | Receitas de CI/CD | 3 |
| A11y Atlas | Critérios de acessibilidade em forma testável | 3 |
| Integration Map | Como produtos e serviços se integram | 3 |

As tarefas e a ordem de execução estão no [plano](plano-refatoracao.md#tarefas).

## Campos previstos

Ponto de partida para o contrato de R-31 e R-41, não esquema fechado.

**Error Atlas**

- produto, linguagem, runtime, framework ou plataforma;
- código e padrão da mensagem, e contexto em que ocorre;
- causas prováveis separadas das confirmadas;
- passos de diagnóstico;
- soluções possíveis e o risco de cada uma;
- versão afetada e versão corrigida, quando comprovadas;
- exemplo mínimo, sem dados sensíveis;
- fontes oficiais separadas de relatos.

Hipótese não é apresentada como solução garantida: a página mostra evidências e nível de confiança.

**SchemaVault**

- tipo: OpenAPI, JSON Schema, AsyncAPI, exemplo de requisição e resposta ou schema de evento. O MVP começa por JSON Schema e OpenAPI;
- formato e versão da especificação;
- conteúdo original, origem e licença;
- resultado da validação, com erros e avisos;
- recursos e operações cobertos;
- ligações com webhooks, sandboxes e casos de teste.

## Relações previstas

`uses`, `validates`, `documents`, `depends-on`, `compatible-with`, `produces`, `mitigates` e `alternative-to`. Cada relação pode ter descrição, evidência, origem, data e versão. Texto parecido não basta para criar uma.

## Confiança e validade

Rótulos que se explicam, em vez de uma nota: fonte oficial conferida, revisado tecnicamente, contribuição da comunidade, rascunho assistido por IA (nunca publicado) e desatualizado ou em revisão. Popularidade aparece separada.

Cada tipo de conteúdo tem seu prazo de revisão: curto para contratos, APIs e sandboxes; por versão principal para ferramentas; por edição da norma para acessibilidade. Um link que abre não prova que o conteúdo continua certo.

## Requisitos

- **Essenciais ao MVP:** pesquisa e filtros, página com fonte e data de verificação, relações, rascunhos, revisão, histórico, taxonomia e aviso de conteúdo incorreto.
- **Depois:** favoritos e coleções, exportação e importação, e sugestão de tags e relações com revisão humana.
- **Futuro:** cotas de API, planos e coleções de equipe.
