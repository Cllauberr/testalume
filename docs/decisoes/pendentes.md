# Decisões pendentes

Só o que ainda precisa de resposta.

## Confirmar escolhas já implementadas

Entraram no código como ponto de partida, sem aprovação explícita:

- sessão de 8 horas, token de acesso de 15 minutos, senha de 12 a 128 caracteres e bloqueio de 5 minutos após 5 erros;
- prazo de 30 dias para apelar;
- tipos de teste (funcional, desempenho, segurança, acessibilidade, usabilidade e compatibilidade) e riscos (baixo, médio e alto) do caso de teste;
- prioridades P0 a P3 e os limites de tamanho do [contrato](../../contracts/testalume-api-v1.draft.yaml);
- fila aberta a todo revisor do módulo e concessões só por comando no servidor.

## Resolver durante o MVP

| Tema | Pergunta | Afeta |
| --- | --- | --- |
| Relações | Apontam para o recurso ou para uma versão? Quais tipos e pares são válidos? E quando um lado é arquivado? | Relações entre recursos |
| Tags | Por enquanto são opcionais em todos os módulos. Algum deve exigi-las? | A definir |
| Categoria | Trocar a categoria de um recurso exige nova versão? | A definir |
| Endereço público | O slug é único por módulo, por idioma ou por ambos? | Páginas públicas |
| Confiança e validade | Quais níveis usar e em quanto tempo cada tipo de conteúdo vence? | Verificação do conteúdo |
| Licenças | Que licenças de fonte são aceitas e como citar o conteúdo? | Error Atlas e SchemaVault |
| Coautores | Como convidar sem expor e-mail nem confirmar que a conta existe? | A definir |
| Divergências de permissão | Mudar o código ou a regra? Ver [autorização](../autorizacao.md#divergências) | A definir |

## Resolver antes de um ambiente compartilhado

- **Hospedagem, região e teto de custo.** Candidato estudado, não escolhido: Azure App Service (Linux), PostgreSQL Flexible Server e Key Vault. Confirmar serviços e preço na região antes de decidir.
- **E-mail:** provedor real. Hoje o envio é simulado e a API só inicia em `Development`.
- **Sessões e limites:** onde guardar as sessões da interface e as chaves de proteção de dados, e como limitar por usuário.
- **Comandos administrativos:** aceito por ora que quem tem acesso ao servidor redefina o segundo fator e conceda papéis sozinho, porque já alcança o banco. Definir quem aprova e como se comprova.
- **Backup:** frequência, retenção, responsável, perda de dados e tempo de parada aceitáveis.
- **Fila editorial:** prazo esperado para uma revisão e para uma apelação.

O ambiente também precisa de HTTPS, banco separado só com dados sintéticos, cofre de segredos e restauração testada.

## Resolver antes de produção

- **Privacidade:** países atendidos (no Brasil, LGPD), revisão jurídica, prazos de retenção de contas, registros de auditoria, logs e backups.
- **Exclusão de conta:** como apagar ou anonimizar sem reescrever o histórico editorial, inclusive nos backups.
- **Autoria pública:** nomes de autores não aparecem ao público. Mostrar um nome ou pseudônimo exige política de perfil e consentimento.
- **Metas:** latência, disponibilidade e volume, depois de conhecer o uso.
- **Marca e domínio:** ver [ADR-003](ADR-003-nome-testalume.md).
