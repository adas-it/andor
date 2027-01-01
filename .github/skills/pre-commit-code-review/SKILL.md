---
name: pre-commit-code-review
description: Pre-commit code review for the Andor repository. Reviews staged and unstaged changes for layer architecture compliance, data-access user isolation, and endpoint/hub/MCP permission enforcement before committing.
---

# Pre-Commit Code Review (Andor)

Use this skill before creating a commit in the `andor` repository. It performs a focused, high-signal review of pending changes across three mandatory pillars:

1. **Arquitetura entre camadas** (Vertical Slices, Akka.NET, Outbox, Result pattern)
2. **Isolamento de dados na camada de acesso a dados** (Defense-in-depth por usuário/membro/tenant)
3. **Permissões em endpoints, SignalR Hubs e MCP tools** (ADR-0010)

---

## Step 1: Collect the Pre-Commit Scope

Inspect only the pending changes first so the review stays fast and focused:

1. Run `git status --short` inside `andor`.
2. Run `git diff --cached` (staged) and `git diff` (unstaged). If there are untracked source/config files, read them.
3. If there are no code, `.csproj`, or configuration changes (e.g., docs/markdown only), report **APROVADO** immediately.
4. Read surrounding code (e.g., base class, `.csproj`, repository, policy handler) **only** when needed to verify a concrete suspicion in the diff.

---

## Accepted deviations (ADR-0012) — never flag these

Read `docs/docs/architecture/adr/0012-accepted-layering-and-actor-deviations.md` before reporting. These are kept on purpose:

- `Andor.Identity.Application` uses EF Core, OpenIddict and ASP.NET Core authentication behind `IIdentityDbContext`.
- `User` and `Notification` writes do not go through Akka actors (their events still ride the Outbox).
- Identity (password reset) and ConfigVault (expiry alert) send the notification request straight to Service Bus with a queue-scoped credential.
- Identity controllers do not extend `BaseController` (own envelope, OAuth and RFC 7591 error formats).
- Binary avatar/thumbnail answers are not wrapped in `DefaultResponse<T>`.

A change that makes one of these risky (for example a second writer of `User`) is still a finding.

---

## Step 2: Audit Checklist

Evaluate every changed/added file against the rules below. Flag only verified issues backed by exact `arquivo:linha`.

### Pillar 1 — Arquitetura entre Camadas

Check `.csproj` diffs and C# `using`/type usage against the 7-project vertical-slice architecture (`Domain`, `Application`, `Contracts`, `Infrastructure`, `Binder`, `RestApi`, `Service`):

- **Direção de dependências:**
  - `*.Domain`: zero dependências de framework (EF Core, ASP.NET, Akka, Service Bus, OpenIddict).
  - `*.Application`: nunca referenciar `Microsoft.EntityFrameworkCore`, `DbContext`, `DbSet<T>`, tipos ASP.NET/OIDC/OpenIddict ou `*.Infrastructure`. Deve depender apenas de abstrações de repositório/serviço.
  - `*.RestApi`: nunca referenciar `Microsoft.EntityFrameworkCore`, `*.Infrastructure`, `*.Domain`, ou `ICommands*Repository`. Deve chamar apenas `*CommandsService` / `*QueriesService` e expor DTOs de `*.Contracts`.
  - `*.Service`: apenas composição (`Program.cs`, Aspire, middlewares, auth). **Controllers não devem ficar em `*.Service`** — pertencem a `*.RestApi`.
- **Isolamento entre módulos (ADR-0006):**
  - Nenhum módulo deve referenciar `*.Contracts` de outro módulo diretamente (exceto `Andor.Foundation.Contracts`). Contratos de eventos de integração devem ser deserializados em tipos próprios do consumidor.
- **Escritas via Akka.NET (ADR-0002):**
  - Comandos que criam ou alteram agregados devem passar pelo fluxo `*CommandsService` → `*ManagerActor` → `*Actor` (com `Become`/`Stash`), e não chamar `ICommands*Repository` diretamente no service/controller.
- **Mensageria via Outbox (ADR-0003):**
  - Nunca publicar eventos de integração diretamente no Azure Service Bus (`IMessageSenderInterface`) dentro de uma requisição HTTP ou handler sem persistir em `OutboxMessage` na mesma transação do banco.
- **Padrão de Controllers e Result:**
  - Controllers devem herdar de `BaseController` (`Andor.Foundation.Api`), obter o usuário autenticado via `ICurrentUserService` (nunca extrair claims manualmente de `HttpContext.User`), e retornar `Result(ApplicationResult<T>)` em vez de montar `Ok`/`BadRequest`/`NotFound` manualmente fora do envelope `DefaultResponse<T>`.

### Pillar 2 — Camada de Acesso a Dados (Isolamento por Usuário e Tenant)

A autorização no controller é a primeira barreira, mas **não substitui** o isolamento na camada de dados (defense-in-depth):

- **Filtro por usuário/membro nas consultas:**
  - Toda query de leitura em `*.Infrastructure` (repositórios/QueryServices) para recursos de usuário ou conta/orçamento deve restringir explicitamente ao usuário autenticado (`loggedUserFilter`, `Members.Any(m => m.UserId == userId)`, ou `UserId == currentUserId`).
  - Verificar se `GetByIdAsync` ou métodos sobrescritos realmente aplicam `loggedUserFilter` (não deixar o campo atribuído sem uso).
  - Em `Budget`/`Accounts`, serviços de aplicação devem preferir métodos escopados por membro (ex.: `GetPartialForMemberAsync`) em vez de consultas abertas (`GetPartialAsync`, `GetByIdAsync` sem `userId`).
- **Validação de relacionamento/pertencimento (IDOR):**
  - Operações por ID filho (ex.: movimentação, anexo, categoria, tópico/mensagem de chat, convite, método de pagamento) devem validar que o recurso pertence ao `AccountId`/`TopicId`/`UserId` informado no escopo autorizado.
- **Resolução de Tenant:**
  - Resolução de tenant/banco de dados deve usar igualdade exata (`==` ou `string.Equals(..., StringComparison.OrdinalIgnoreCase)`), **nunca** `Contains`, `StartsWith` ou matching por substring.

### Pillar 3 — Permissões em Endpoints, SignalR Hubs e MCP Tools (ADR-0010)

Modelo obrigatório para recursos de orçamento: `Allowed = Authenticated ∧ MemberOfBudget ∧ RoleHasPermission ∧ PlanHasFeature`.

- **Autenticação obrigatória:**
  - Todo novo controller/endpoint deve exigir `[Authorize]` (na classe ou na action). `[AllowAnonymous]` só é aceitável em endpoints comprovadamente públicos (login/OIDC, health check, webhooks com verificação criptográfica de assinatura como Stripe `EventUtility.ConstructEvent`).
- **Semântica HTTP ↔ Permissão:**
  - A policy/permissão deve corresponder exatamente à operação executada:
    - `GET` → `*.View`
    - `POST` (criação) → `*.Create`
    - `PUT`/`PATCH` → `*.Edit`
    - `DELETE` (ou ações destrutivas/encerramento) → `*.Delete`
  - Endpoints que mutam múltiplos domínios/recursos (ex.: seed de categorias + métodos de pagamento) devem exigir todas as permissões correspondentes.
- **Escopo do parâmetro de rota/query:**
  - Endpoints protegidos por `AccountOperationHandler` devem expor `{accountId}` (ou `{id}` / query `accountId`) compatível com o handler, e **nunca** confiar em um `accountId` diferente vindo no body sem validar que corresponde ao da rota.
- **SignalR Hubs e MCP Tools:**
  - Métodos de Hub (ex.: `JoinAccount`, envio de mensagens) e tools MCP (`LemvenMcpTools`) devem verificar `IMemberPermissions.HasAsync(...)` com a permissão específica do recurso consultado/mutado (ex.: listar categorias exige `Categories.View`, não `Transactions.View`).
- **Zero acesso implícito de Admin:**
  - Pertencer ao grupo `Admin` no Identity **nunca** concede acesso a dados de orçamentos de terceiros.
- **Endpoints de teste:**
  - Qualquer controller/action de suporte a testes deve estar protegido por `[TestSupport]`.

---

## Known Non-Issues (Do Not Flag as False Positives)

- `TestSupportController`s decorados com `[TestSupport]` (retornam 404 em produção/quando desabilitado).
- Exportação gratuita de portabilidade de dados em `LimitsController` (`POST export` / `GET export/{exportId}`), que intencionalmente não exige a feature paga `Reports.Export`.
- Webhooks externos que validam assinatura criptográfica no corpo antes de processar (ex.: Stripe).
- Serviços placeholder (`Assets`, `Goals`, `Tasks`) que possuem apenas `*.Service` com `/` e `/health`.

---

## Step 3: Report Format

Return a concise, actionable report in Portuguese (or matching the user's language):

1. **Veredito:**
   - **BLOQUEAR COMMIT** — se houver qualquer achado **Crítico** ou **Alto**.
   - **APROVADO COM RESSALVAS** — se houver apenas achados **Médio** ou **Baixo**.
   - **APROVADO** — se nenhum problema for encontrado no diff.
2. **Lista de achados** (ordenados por severidade: `Crítico` → `Alto` → `Médio` → `Baixo`), cada item contendo:
   - **Severidade e Pilar** (`Arquitetura` | `Acesso a Dados` | `Permissões`)
   - **Local:** `caminho/do/arquivo.cs:linha`
   - **Problema:** o que foi violado e qual o risco concreto
   - **Correção sugerida:** ajuste mínimo e objetivo
3. **Resumo:** contagem por severidade e confirmação se o commit está liberado.

Do **not** modify files automatically during the review unless the user explicitly asks to fix the findings.
