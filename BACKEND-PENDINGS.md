# Backend pendings — Kenobi frontend ↔ Andor backend

This document lists backend work that the frontend (`kenobi`) already expects or will expect,
so that when each item is implemented on `andor` matching the contract below, the frontend
should work without further changes on its side.

It was written while implementing the "Categoria e método de pagamento" design spec
(`Categoria e método de pagamento/design_handoff_settings/`) on the frontend only — no backend
code was touched in that pass. Everything here is a suggestion to keep the two sides aligned;
adjust freely, just keep the frontend slices in `kenobi/src/store/slices/*.ts` in sync if a
route/shape changes.

Legend: 🔴 blocks a shipped frontend screen today · 🟡 nice-to-have / edge case · 🔵 future work, not started anywhere yet.

---

## 1. Category — update & delete ✅ resolvido (spec `specs/categorias-pagamentos/IMPLEMENTACAO.md`; ver `docs/docs/domains/budget.md` › Categorias e formas de pagamento)

Today `Andor.Accounts.RestApi/AccountCategoriesController` only has Create + Read
(`POST`/`GET v1/account/{accountId}/category`). The new "Configurations → Categories" screen
(`kenobi/src/views/pages/configurations/CategoriesAndPaymentMethods.tsx`) and the
"Edit Category" modal (`.../components/CreateCategoryDialog.tsx`) already call:

```
PUT    v1/account/{accountId:guid}/category/{categoryId:guid}
DELETE v1/account/{accountId:guid}/category/{categoryId:guid}
```

Suggested request body for `PUT` (mirrors `CreateCategoryInput` plus the new fields in §3):

```csharp
public record UpdateCategoryInput
{
    public string Name { get; init; }
    public string Description { get; init; }
    public int TypeId { get; init; }
    public string? Avatar { get; init; }   // see §3
    public string? Color { get; init; }    // see §3
}
```

`DELETE` should be a soft delete (`Category.IsDeleted`, matching the existing domain flag) and
should fail with a clear error code if the category still has sub-categories or linked
financial movements — the frontend shows the server error via the snackbar but doesn't have a
dedicated "category has movements" confirmation flow yet, so a descriptive `AccountErrorCode`
is enough for now.

Frontend call sites: `kenobi/src/store/slices/categoriesMovement.ts`
(`useUpdateAccountCategoryMutation`, `useDeleteAccountCategoryMutation`).

## 2. SubCategory — update & delete ✅ resolvido (spec `specs/categorias-pagamentos/IMPLEMENTACAO.md`; ver `docs/docs/domains/budget.md` › Categorias e formas de pagamento)

Same gap as above, mirrored for `AccountSubCategoriesController`:

```
PUT    v1/account/{accountId:guid}/sub-category/{subCategoryId:guid}
DELETE v1/account/{accountId:guid}/sub-category/{subCategoryId:guid}
```

`UpdateSubCategoryInput` can mirror the existing `CreateSubCategoryInput`
(`Name`, `Description`, `CategoryId`, `DefaultPaymentMethodId`). Delete should block (or ask to
confirm, per the design spec §1b "Interactions & Behavior") when the sub-category already has
linked movements — same pattern as category delete.

Frontend call sites: `kenobi/src/store/slices/subCategoriesMovement.ts`
(`useUpdateAccountSubCategoryMutation`, `useDeleteAccountSubCategoryMutation`).

Note: **creating** a sub-category already works end-to-end today (`POST .../sub-category`), so
the "New Category" modal (spec §1b) can create a category + several sub-categories in one flow
right now by issuing one `POST .../category` followed by N `POST .../sub-category` calls — no
new "combined" endpoint is needed for create, only for edit/delete.

## 3. Category — Avatar/Color fields ✅ resolvido (spec `specs/categorias-pagamentos/IMPLEMENTACAO.md`; ver `docs/docs/domains/budget.md` › Categorias e formas de pagamento)

The design spec's "New Category" modal (`02-criar-categoria.md`) has an "Icon & Color" picker
that has no backend field to persist into. Today's `Category` domain entity and `CategoryOutput`
DTO have no `Avatar`/`Color` (the frontend `Category` type carries an `avatar: string` field
that was already unused dead weight before this change — now it's actually wired to the new UI).

Suggested: add two nullable string columns to `Category` (`Avatar`, `Color`), returned in
`CategoryOutput` and accepted in `CreateCategoryInput`/`UpdateCategoryInput`. The frontend picks
`Avatar` from a small fixed key set (`local_grocery_store`, `account_balance`, `maps_home_work`,
`commute`, `school`, `important_devices`, `medication_liquid`, `groups`, `skateboarding`,
`savings` — see `kenobi/src/views/pages/configurations/components/CategoryIconPicker.tsx`) and
`Color` as a hex string (e.g. `#ffab91`). No validation needed beyond "is one of the known keys"
if you want to be strict, otherwise a free string is fine since the frontend already falls back
to a default icon/color when the value is unknown.

## 4. PaymentMethod — kind + credit card fields ✅ resolvido (spec `specs/categorias-pagamentos/IMPLEMENTACAO.md`; ver `docs/docs/domains/budget.md` › Categorias e formas de pagamento)

This is the biggest gap and has a **naming clash** worth resolving deliberately, not blindly:

- Today's `PaymentMethod.Type` (`MovementType`: Money Deposit / Money Spending) is unrelated to
  the new "Type" field in the design spec (`03-metodo-pagamento.md`), which is really a
  **payment-method kind**: Cash / Debit / Credit / Transfer / Automatic Debit / Withheld at
  Source.
- The new modal (`kenobi/src/views/pages/configurations/components/CreatePaymentMethodDialog.tsx`)
  does **not** show a Money-Deposit/Spending selector at all — it only asks for the new "kind".
  The frontend currently sends a hardcoded `typeId: 2` (Money Spending) just to satisfy today's
  required field, which is almost certainly wrong for e.g. a "Salary transfer" payment method
  used on deposits. **Please double check with product/design whether `PaymentMethod.Type`
  (movement type) should be dropped entirely now that sub-categories already carry their own
  movement type, or whether it should stay and get its own UI control.**

Suggested `PaymentMethodKind` enum (frontend numbering, adjust freely, just keep both sides in
sync):

```
1 = Cash, 2 = Debit, 3 = Credit, 4 = Transfer, 5 = AutomaticDebit, 6 = WithheldAtSource
```

Suggested fields to add to `PaymentMethod` domain + `PaymentMethodOutput` /
`CreatePaymentMethodInput` (new `UpdatePaymentMethodInput` too, see below):

```csharp
public int Kind { get; init; }                 // PaymentMethodKind
public int? ClosingDay { get; init; }           // 1–31, Credit only
public int? DueDay { get; init; }               // 1–31, Credit only
public decimal? Limit { get; init; }            // >= 0, Credit only, optional
public bool? RolloverAfterClosingDay { get; init; } // Credit only — "purchases after closing go to next month's bill"
```

Validation per the design spec (`03-metodo-pagamento.md` → "Validação / erros"): `ClosingDay`/
`DueDay` required and in `1..31` only when `Kind == Credit`; `Limit` optional but must be `>= 0`
when present; `Name` required and unique among the account's payment methods.

## 5. PaymentMethod — update & delete ✅ resolvido (spec `specs/categorias-pagamentos/IMPLEMENTACAO.md`; ver `docs/docs/domains/budget.md` › Categorias e formas de pagamento)

Same Create-only gap as Category/SubCategory:

```
PUT    v1/account/{accountId:guid}/payment-method/{paymentMethodId:guid}
DELETE v1/account/{accountId:guid}/payment-method/{paymentMethodId:guid}
```

Delete should block (soft-delete guard) when the payment method is still referenced by a
sub-category's `DefaultPaymentMethod` or by financial movements.

Frontend call sites: `kenobi/src/store/slices/paymentMethodsMovement.ts`
(`useUpdateAccountPaymentMethodMutation`, `useDeleteAccountPaymentMethodMutation`,
`useCreateAccountPaymentMethodMutation` already sends the new `kind`/credit-card fields from §4,
today's backend will just ignore/reject the extra fields until it's extended).

---

## 6. Users — profile update / change password / deactivate 🔴

Unrelated to this feature, but a pre-existing gap the frontend already assumes is fixed:
`kenobi/src/store/slices/users.ts` calls these, and only `GET`/`POST v1/users` exist today in
`Andor.Users.RestApi/UsersController`:

```
PUT    v1/users              — update the current user's profile (name, phone, birthday, avatar…)
PATCH  v1/users/change-password
POST   v1/users/deactivate-account
```

`PUT v1/users` should accept whatever `UserFullFill` sends today
(`kenobi/src/types/user.ts`) — at minimum `firstName`, `lastName`, `email`, `phone`, `birthday`,
`avatar`, `avatarThumb`. See §7 for how `avatar`/`avatarThumb` should actually get populated.

## 7. Avatar upload 🔵

The profile page (`kenobi/src/views/application/users/profile/Profile.tsx`) has an "Upload
Avatar" button today with **no click handler** — it's a dead placeholder. There is no upload
endpoint anywhere in the backend (`grep` for `avatar|upload|IFormFile` across `Src` only turns
up the unrelated `ParticipantOutput.Avatar` string field on account participants, itself
unpopulated).

Suggested contract:

```
POST v1/users/avatar   — multipart/form-data, field name "file", image only, size-limited
                          → { "avatarUrl": "https://...", "avatarThumbUrl": "https://..." }
```

This needs a storage decision (Azure Blob Storage is the natural choice given the rest of the
stack is already on Azure App Service) plus basic validation (content-type allow-list, max size,
maybe a thumbnail generation step for `avatarThumbUrl`). Once this exists, wire the frontend's
"Upload Avatar" button to open a file picker, call this endpoint, then call `PUT v1/users` (§6)
with the returned URLs — that part is pure frontend work once the endpoint exists, not included
in this pass.

## 8. Chat ✅ implementado (specs `specs/chat-conta/` e `specs/chat-painel/`; ver `docs/docs/domains/chat.md`)

Módulo novo `Andor.Chat.*` (7 projetos, schema `Chat`, `chat-api` no AppHost, rota YARP `/chat/{**catch-all}`), hub
SignalR `/chat/hubs/chat`, Azure SignalR Service pelo segredo `chat-signalr` do ConfigVault (vazio = em memória).
Kenobi: `src/chat/` (`@microsoft/signalr` 8.0.7), tela `/chat` e painel no cabeçalho.

- 🟡 **Criar no Azure:** o recurso SignalR (colar a connection string em `chat-signalr`), a subscription
  `chat-movement-changes` no tópico `andor-accounts-events(-dev)` e o tópico `andor-chat-events(-dev)`; segredos
  `chat-database` e `chat-servicebus`; token `configvault-chat-token` no AppHost (`--vault-provision`).
- 🟡 **Tipos de notificação no Admin portal (Communications):** `chat.topic_opened` (app + e-mail, "{author} perguntou
  sobre um movimento seu"), `chat.topic_reply` e `chat.mention` (app). Sem eles o Communications descarta o pedido.
- 🟡 **Nomes:** em vez do read model `ChatMember` alimentado por `UserCreatedDomainEvent`, o chat lê os membros (com
  nome) do Accounts em `GET chat-access` a cada requisição, com o token de quem chama. Nunca fica desatualizado, mas é uma
  chamada a mais por requisição (cache por escopo). As mensagens de sistema enviadas em tempo real pelo consumidor vão sem
  nome do editor; a tela resolve pelo id nos membros da conta.
- 🔵 **Retenção:** apagar tudo ao excluir a conta depende do evento de conta excluída, que ainda não existe.
- 🔵 **Rate limit (30/min) em memória:** por réplica. Com várias réplicas, mover para Redis/Azure.
- 🔵 **Não lidas** contam lendo as mensagens da conta (sem contador materializado): ok para famílias; para contas muito
  ativas, materializar por tópico.
- 🔵 **Busca de membros do `@nome`:** casa primeiro nome ou nome completo; nomes com espaço só pelo primeiro nome.

## 9. Existing raw WebSocket endpoint — clarify its role 🟡

`Andor.Accounts.Service` already wires a raw ASP.NET Core WebSocket endpoint
(`app.UseWebSockets()` + `/ws?id={clientId}&sessionId={sessionId}` in `Program.cs`, backed by
`WebSockets/WebSocketMessages.cs` and `WebSockets/Class.cs`). It looks like a push mechanism,
but the frontend's `WebSocket.tsx` component doesn't actually open a `WebSocket` connection —
it's an RTK Query polling wrapper despite the name. Worth checking who (if anyone) currently
calls `IWebSocketMessage.SendAsync` server-side, and deciding whether real-time notifications
(cash-flow refresh, future chat) should consolidate on SignalR instead of carrying two
real-time stacks.

---

## 10. Invite members modal (Etapa 5 of the design handoff) 🔴🟡

Implemented on the frontend this pass: `kenobi/src/ui-component/cards/InviteMembersDialog.tsx`
(replaces the old empty `ShareDialog` stub), triggered by the new "Invite" button on
`AccountSelectorCard.tsx`. **The floating chat bubble described in the same spec file
(`05-invite-members.md`) was intentionally NOT built — chat is deferred to a later pass using
SignalR, per direction from the project owner. See §8.**

What's already wired to real endpoints:
- Send invite: `POST v1/account/{accountId}/invites` (`InviteInput{Email, PermissionKey}`) — works today.
- List invites / derive "pending": `GET v1/account/{accountId}/invites`, filtered client-side to
  `IsActive && !IsAccepted` — works today.
- Members tab reads `GET v1/account/{id}` → `AccountOutput.Participants` — works today, but see
  the gap below, the data is mostly empty.

What's missing, needed to make the modal fully functional. The frontend now calls every one of
these mutations already (see `kenobi/src/store/slices/invites.ts`) and shows a friendly
"not available yet" toast/tooltip on failure — nothing further to change on the frontend once each
of these lands, only the exact request/response shape should be double-checked against what's
below:

- **Cancel a pending invite** 🔴 — no endpoint. `Invite.Deactivate()` already exists on the domain
  entity (`Src/Budget/Andor.Accounts.Domain/Invites/Invite.cs`), nothing calls it. Suggested:
  `DELETE v1/account/{accountId}/invites/{inviteId}` (Owner-only), calling `Account.CancelInvite`
  (new domain method wrapping `Invite.Deactivate()`, mirroring how `RemoveMember` is guarded).
  Frontend calls this from `useCancelInviteMutation` — 404s today.
- **Member name/email/avatar/role on `AccountOutput`** 🔴 — `ParticipantOutput` already has the
  right shape for `FullName`/`Avatar`/`AvatarThumbnail`/`Status` but
  `AccountMapperExtensions.ToAccountOutput` only ever sets `Id`. Also needs: an `Email` field (not
  on `ParticipantOutput` at all today), and a `PermissionKey`/`PermissionName` pair (mirroring
  `InviteOutput`). Today the frontend renders each member row with just an initial-letter avatar,
  no email line, and a role `<select>` stuck on a disabled "Unknown role" placeholder because
  there's nothing to preselect — once `PermissionKey` is populated the same `<select>` will show
  and drive the real role immediately, no frontend change needed.
- **Remove a member** 🔴 — no endpoint. `Account.RemoveMember(User, Guid)` is fully implemented
  and already blocks removing the last Owner. Suggested:
  `DELETE v1/account/{accountId}/members/{userId}` (Owner-only). Frontend calls this from
  `useRemoveMemberMutation` on every row where `permissionKey !== Owner`; because `permissionKey`
  isn't populated yet (see above), the button is conservatively kept **disabled** for every member
  today rather than guessing who the Owner is — it activates automatically once the role field
  exists.
- **Change a member's role** 🟡 — no endpoint **and no domain method** (`Account` has no
  `ChangeMemberPermission`/`UpdateMemberRole`). Frontend's Members tab already has a role
  `<select>` wired to `useUpdateMemberRoleMutation` (`PUT v1/account/{accountId}/members/{userId}`,
  body `{ permissionKey }` — suggested shape, adjust freely) — it 404s today, needs new domain
  logic before it's worth turning on server-side.
- **Invite link (shareable, no-email invite)** 🔵 — the design spec (`05-invite-members.md`) has a
  "copy invite link" affordance; there is **no concept of a shareable/tokenized invite** in the
  domain at all today (only "invite this exact email" or "invite this exact existing user"). The
  frontend now renders the box from the design (dashed border, link icon, "Copy link" button) for
  visual fidelity, but it's permanently disabled with a tooltip explaining why — no fake link is
  generated or copied. Turning it on for real needs a new invite-by-token flow (generate a link
  with an embedded, single-use or expiring token; a `GET`/`POST` to redeem it) designed from
  scratch.
- **Invite `Message` field** 🟡 — the modal's optional "personal message" textarea is present in
  the UI for fidelity with the design but isn't sent anywhere — `InviteInput` has no `Message`
  field, and there's no invite email template in `Andor.Communications` documented as consuming
  one. If invite emails should carry a custom message, add `Message` to `InviteInput` and thread
  it through to whatever sends the invite email.

## 11. Account settings modal (Etapa 4) ✅ frontend done, backend thin — Profile revamp (Etapa 6) still not started 🔵

Progress on the 6-stage design handoff (`Categoria e método de pagamento/design_handoff_settings/README.md`):

- ✅ 1d Configurations list, 1b Create category, 1c New payment method (earlier pass)
- ✅ 3a Invite members modal (earlier pass, chat bubble excluded)
- ✅ **3c Account settings** (`04-account-settings.md`, this pass) —
  `kenobi/src/ui-component/cards/AccountSettingsDialog.tsx`, triggered by the new "Manage
  accounts" button on `AccountSelectorCard.tsx` (opening it closes the Invite modal and vice
  versa, per spec). Left rail lists the user's accounts (`accountsList` from `AccountContext`,
  already available — no extra request needed); clicking one loads its detail
  (`GET v1/account/{id}`) into the right panel: name/currency fields, an inline "Invite member"
  form, the same disabled invite-link placeholder as §10, a Members list with an editable role
  `<select>` and a remove button, Pending invites, and a "Danger zone" card with **both** "Delete
  account" and "Leave account" as separate buttons (each behind a type-the-account-name inline
  confirmation step) — see the note below on why both are shown instead of switching on the
  user's role.

  Backend readiness is thin, and the frontend already calls every one of these — same "will just
  work once implemented" pattern as §1–§10:
  - **List accounts** ✅ works today: `GET v1/account` (used for the rail via `AccountContext`,
    which already includes `Participants` per account — that's how the rail shows a member count
    with zero extra requests).
  - **Get one account** ✅ works today: `GET v1/account/{id}` (right panel detail).
  - **Update account name/currency** 🔴 — no endpoint; `AccountInput` is create-only and there's
    no domain method to change `Currency` post-creation. Frontend calls
    `PUT v1/account/{id}` with body `{ name, currencyId }` (`useUpdateAccountMutation`,
    `kenobi/src/store/slices/account.ts`) — **`currencyId` is a guess**, assumed to stay an ISO
    code string (`"BRL"`/`"USD"`/`"EUR"`, hardcoded list on the frontend for now, matching what
    `AccountInput.CurrencyId` looks like it expects at creation) — please confirm/correct the
    shape once this is actually implemented, whether it should reference `Currency.Id` (a real
    id) instead.
  - **Delete account** 🔴 — no endpoint; `Account.SoftDelete(Guid)` is fully implemented
    (Owner-only). Frontend calls `DELETE v1/account/{id}` (`useDeleteAccountMutation`).
  - **Leave account** 🔴 — no endpoint **and no domain method at all** (self-removal by a
    non-Owner is a different operation from `RemoveMember`, which is Owner-removing-someone-else).
    Frontend calls `POST v1/account/{id}/leave` (`useLeaveAccountMutation`) — needs new domain
    logic designed from scratch (and should presumably reuse the "block removing the last Owner"
    guard `RemoveMember` already has, for the case an Owner tries to leave instead of transferring
    ownership or deleting).
  - **Currency on `AccountOutput`** 🔴 — `Account.Currency` exists on the domain aggregate but
    isn't mapped to `AccountOutput`/`ListAccountOutput` at all, so the modal's currency field has
    nothing to preselect today (defaults to `"BRL"`).
  - Member role `<select>`, remove button, invite/cancel-invite, and the invite-link placeholder
    reuse the exact same (already documented) gaps as §10 — nothing new there, just reused in a
    second surface.

  **On "Delete account" vs. "Leave account"**: the design spec says the card should show only one
  of the two, switching on whether the current user is that account's Owner. There is currently no
  way for the frontend to know that (no `PermissionKey` for the current user on any account —
  same root gap as §10's member-role note), so rather than guess wrong, both destructive actions
  are shown side by side and left for the backend to authorize/reject appropriately (Owner-only for
  delete, non-Owner-only — or Owner-excluded — for leave). Once per-account role is exposed
  (probably via the same `GET v1/account` response, e.g. a `CurrentUserPermissionKey` field), swap
  this back to a single conditional button — no other change needed.

- ⬜ **3b Profile page revamp** (`06-profile.md`) — Profile/Security tabs, a "Sessions" list with
  per-session "Revoke", and a link out to the Account settings modal instead of the current
  Profile page's inline shared-account UI. Needs §6 (`PUT /v1/users`, change-password) plus a new
  sessions-list concept (list + revoke a specific refresh token/session) that doesn't exist
  anywhere in `Andor.Users`/`Andor.Authentication.Jwt` today. Not started on either side yet.

## 12. Template vs. custom Category/SubCategory/PaymentMethod — `IsTemplate` not exposed on any output ✅ resolvido (spec `specs/categorias-pagamentos/IMPLEMENTACAO.md`; ver `docs/docs/domains/budget.md` › Categorias e formas de pagamento)

Confirmed business rule (per the project owner): **template** categories/sub-categories/payment
methods — the seeded, shared ones with `Owner == null` (`Category.IsTemplate`,
`Tests/Budget/Andor.Accounts.Domain.Tests` already has `AccountAddTemplateCategoryTests` covering
this concept) — must **not** be editable by an account's users. Only **custom** ones (created by
that account, `Owner != null`) can be edited. Templates can still be **removed from the account**
(distinct from editing them), but not renamed/re-typed/re-iconed/etc.

**None of `CategoryOutput`, `SubCategoryOutput`, `PaymentMethodOutput` expose this today** — there
is no `IsTemplate` (or `Owner`) field on any of the three DTOs, so the frontend has no way to tell
template rows from custom ones.

What the frontend already does about it (`kenobi/src/views/pages/configurations/CategoriesAndPaymentMethods.tsx`):
- `Category`, `SubCategory`, `PaymentMethod` (`types/app/financial-movement.ts`) all got an
  optional `isTemplate?: boolean` field.
- In all three list tabs, a row with `isTemplate === true` hides the **Edit** icon entirely, shows
  a small "Template" badge next to the name, and the **Delete** icon's tooltip switches to "Remove
  from account" instead of "Delete" (same click handler/endpoint for now — see below).
- **This does nothing yet**: since the field doesn't exist in any API response, every row is
  currently treated as `isTemplate: false` (falls back to "editable"), so today's behavior is
  unchanged. The UI will start enforcing the rule automatically the moment the field is added —
  no further frontend work needed for the read side.

What's needed on the backend:
- Add `IsTemplate` (bool) to `CategoryOutput`, `SubCategoryOutput`, `PaymentMethodOutput` — derived
  the same way the domain already does it (`Owner == null`), mapped in each corresponding
  `*MapperExtensions`.
- **Semantic decision needed**, not just plumbing: today's `DELETE`/soft-delete endpoints (§1, §2,
  §5 above, once built) operate on the entity itself. For a template, "remove from account" is
  presumably a different operation — e.g. unlinking/hiding that template from this one account's
  view, without touching the shared template record other accounts still use — rather than a
  delete on the template itself. Whoever implements §1/§2/§5 should decide whether that's the same
  endpoint with different internal behavior based on `IsTemplate`, or a genuinely separate
  "remove-template-from-account" action. The frontend currently calls the same `deleteX` mutation
  for both cases and just changes the tooltip text — happy to adjust the call shape once the real
  contract is decided.
- Server-side enforcement: even once the UI stops offering an Edit button for templates, the
  update endpoints (§1/§2/§5) should still reject an edit attempt on a template server-side
  (defense in depth — don't rely on the UI hiding the button).

---

## 13. Onboarding e assinatura: pendências (spec `specs/onboarding-assinatura/IMPLEMENTACAO.md`)

- 🔴 **Identity: redefinição de senha por e-mail não existe.** Quando o ticket de criação de senha expira (30 min) ou se
  perde (outra aba, sessionStorage limpo), a tela 01b mostra "O link expirou" e manda para `/forgot-password`, que hoje só
  existe no front. Falta `POST api/account/forgot-password` + e-mail com link + `POST api/account/reset-password` no
  Identity (sem reabrir o Onboarding).
- 🔴 **Communications: consumir `SubscriptionTrialWillEnd`.** O Subscriptions publica o evento (Outbox) no
  `customer.subscription.trial_will_end`; falta o consumer e o template "seu teste termina em 3 dias".
- 🟡 **Budget API: nome do responsável pela cobrança.** `GET v1/account/{id}/entitlements` só expõe `isBillingOwner`. A
  tela 09 (falha de pagamento) mostra aos outros membros um texto genérico ("Peça para o responsável pela cobrança
  atualizar o cartão") até a API expor o nome do billing owner.
- 🟡 **Identity: CORS de produção.** `POST api/account/initial-password` é chamado do browser; o `Cors:AllowedOrigins` do
  `appsettings.json` só tem origens locais. Confirmar que a origem de produção do Kenobi está na configuração do ambiente.
- 🔵 **Fora do escopo:** preço anual e seletor Mensal/Anual; pagamento dentro do app (Payment Element, Express Checkout,
  3-D Secure); cupons além do de retenção; impostos.

## 14. Orçamento anual: pendências (spec `specs/orcamento-anual/IMPLEMENTACAO.md`)

- ✅ ~~**`AccountOutput.Currency.Iso` traz o símbolo.**~~ Corrigido (spec de categorias e pagamentos). `AccountMapperExtensions.ToAccountOutput` monta
  `CurrencyOutput(id, name, symbol)`, então `iso` vale `"R$"`. O Kenobi usa esse campo como prefixo do valor nos
  movimentos e meios de pagamento, por isso não foi corrigido aqui: ao corrigir, trocar esses usos por `symbol`.
  `AnnualBudgetOutput.Currency` já vem certo (`iso` e `symbol`).
- ✅ ~~`GET .../sub-category` e `GET .../category` sem itens respondem 400~~: agora respondem lista vazia (também
  `GET .../payment-method`).
- 🔵 **Orçado x Realizado:** o `GET .../budget/{year}` não traz valores realizados (fora do escopo).

## 15. Categorias e formas de pagamento: pendências

- 🟡 **Assinatura `accounts-member-profiles`** no tópico `andor-users-events` (Service Bus): precisa ser criada em cada
  ambiente para o `MemberProfileSyncConsumer` (nomes dos membros). Os membros que já existiam (semeados como "Membro")
  recebem o nome no próximo acesso (`MemberProfileFromTokenMiddleware`, só quando o perfil falta ou é "Membro"):
  primeiro do Users (`GET v1/users/{id}` com o token do próprio usuário; `Users:BaseUrl`, padrão
  `https+http://user-service`, precisa ser configurado fora do Aspire), senão da claim `name` (o fallback de e-mail do
  Identity é ignorado). Usuários novos recebem o nome também pela mensagem `request-account-creation`.
- 🟡 **Users: evento de alteração de nome (`UserUpdated`).** Hoje só o `UserCreatedDomainEvent` alimenta o
  `MemberProfile`; um nome trocado no perfil não chega ao Accounts.
- 🟡 **Revisar `Accounts.PaymentMethodKindBackfill`** depois da migration `CategoriesAndPaymentMethods`: formas cujo tipo
  não foi reconhecido pelo nome ficaram como `Transfer`.
- ✅ **"(f) Fatura deste mês" / "(g) do próximo mês"** foram retiradas (migration `CategoryActiveAndRetiredCardBills`);
  toda conta nova recebe o cartão "Credit Card" (fecha 30, vence 10).
- 🟡 **Matriz de papéis:** por padrão o Editor cria, mas não edita nem exclui categorias e formas de pagamento
  (`categories.edit/delete`, `paymentMethods.edit/delete` só no Owner). Ajustável no Admin Portal.

## 16. Lista de movimentos: pendências (spec `specs/lista-movimentos/IMPLEMENTACAO.md`)

- 🟡 **Secret `movements-blob-connection`** (ConfigVault → `Attachments:ConnectionString`). Sem ele os anexos ficam em
  memória (só serve para rodar localmente); o container `movement-attachments` é criado privado no primeiro upload.
- 🔵 **Purga da lixeira** (`FinancialMovementPurgeJob`, a cada 6 h) roda em cada instância do `accounts-api`; é
  idempotente, mas com várias réplicas vale mover para um job único.

## 17. Adicionar movimentação / importação por IA: pendências (spec `specs/adicionar-movimentacao/IMPLEMENTACAO.md`)

- 🟡 **Secret `anthropic-api-key`** (ConfigVault → `Ai:ApiKey`). Sem ele o `ai-draft/status` responde `enabled: false` e o
  front esconde "Importar de PDF". Modelo e parâmetros em `Ai:*` do `appsettings` do accounts-api (padrão
  `claude-haiku-5-5`, effort `low`, 4000 tokens, 45 s).
- 🔵 **Teste com a API real:** os testes `Category=External` usam respostas gravadas; a API real só é chamada com
  `LEMVEN_AI_REAL=1` e a chave (`Fixtures/AiAnswers/README.md`). Gravar de novo quando mudar o prompt, o formato ou o modelo.
- 🔵 **Contagem de páginas** do PDF é heurística (`/Type /Page`); PDFs com a árvore de páginas comprimida passam e a API
  é quem recusa o que for grande demais.
- 🔵 **Transferência** entre contas/formas: fora do escopo do modal v3 (aba desabilitada "Em breve").
- 🔵 **Holerite + "Repetir todo mês":** a gravação do holerite (`POST ai-draft/{id}/movements`) não cria recorrência;
  cada holerite é importado no seu mês. Se quiser previsão de salário, falta ligar a recorrência ao lote.

## 18. Importar movimentos (planilha): pendências (spec `specs/importar-movimentos/IMPLEMENTACAO.md`)

- 🟡 **Aviso "{nome} importou N movimentos" (Communications).** O `AccountFinancialMovementsImportedDomainEvent` já sai
  pelo Outbox (lote, quantidade, autor, arquivo); falta o tipo de notificação e o consumer, como no §16.
- 🔵 **Sugestão por IA para nomes sem histórico** (spec §3.6, opcional, fase 2): não implementada. O caminho é
  `IDocumentExtractor.ClassifyNamesAsync` com `Ai:ImportSuggestionsEnabled`, contando 1 uso de `ai.imports.monthly`.
- 🔵 **Validação dependente** da Subcategoria (`INDIRECT(INDEX(...MATCH(...)))`) gerada e conferida por teste; falta
  abrir uma vez no Excel e no LibreOffice para confirmar a lista suspensa.
- 🔵 **Rótulos dos templates na planilha** (`Import/Templates/labels.{lang}.json`) são uma cópia das mensagens do
  Kenobi; rode `tools/ImportTemplateGenerator` com o kenobi ao lado depois de mudar as traduções dos templates.
- 🔵 **Medição com 500 linhas** (alvo < 3 s) só em InMemory nos testes; medir no SQL Server de homologação.

## 19. Importar de PDF na lista (extrato → revisão da planilha): pendências

Dois fluxos de IA, de propósito: **"Novo movimento" → Importar de PDF** continua lendo **um** documento (conta, recibo,
holerite) e anexa o arquivo ao movimento; **"Importar de PDF" na lista** lê um **extrato bancário ou fatura de cartão**
(`POST import/statement-preview`, `IStatementExtractor`) e cai na mesma revisão/importação da planilha
(`/movements/import?from=pdf`), com `Source = statement` → origem `pdf_import_ai`. Conta 1 uso de `ai.imports.monthly`.

- 🟡 **Timeout:** um extrato de ~90 linhas leva bem mais que uma conta. `Ai:StatementTimeoutSeconds` (180 s) e
  `Ai:StatementMaxTokens` (20000); o YARP ganhou `HttpRequest.ActivityTimeout = 00:03:30` no `accounts_cluster` (o padrão
  é 100 s). No Azure App Service o limite fixo é 230 s: extratos muito longos dariam "Não consegui ler agora". Se virar
  problema: streaming + job assíncrono (polling) em vez de uma requisição longa.
- 🔵 **Sem cache por hash:** reenviar o mesmo extrato ("Trocar arquivo" e voltar) chama a IA de novo e conta outro uso.
  O rascunho (`AiDraft`) guarda um movimento só; para cachear, guardar as linhas propostas por hash por 24 h.
- 🔵 **Arquivo do extrato não é anexado** a nenhum movimento (seria um anexo de N movimentos). Só o nome fica na origem.
- 🔵 **Pagamento da fatura no extrato bancário** (ex.: "PAG.CARTAO CLAS.CEMG"): vem como despesa comum; a importação
  recusa a forma "Pagamento de fatura", então a pessoa marca "Não importar" ou lança pela tela do movimento.
- 🔵 **Teste com a API real:** `RealApi_ReadsABankStatement` / `ReadsACardStatement` / `ReadsASingleBillAsOneRow` em
  `AnthropicExtractorExternalTests`, com extratos fictícios (`Fixtures/Statements/`) e respostas gravadas.

## 20. Orçamento × Realizado, Dashboard, Plano e uso: pendências

- 🟡 **Saldo inicial da conta não existe:** o dashboard calcula o saldo a partir dos movimentos (começa em 0). A projeção
  do CashFlow não segue as regras do cartão; o dashboard não a usa.
- 🔵 **Faturas da Stripe** (`GET v1/me/billing/invoices`) com cache de 60 s em memória.
- 🔵 `AiUsage` agora tem `UserId` e `Kind` (`document_read` / `statement_read`); usos antigos ficam sem usuário.

## 21. Configurações da conta: pendências (spec `specs/configuracoes-conta/IMPLEMENTACAO.md`)

- 🔵 Histórico da conta guardado 12 meses (`AccountEventRetentionJob`); "Restaurar" só para itens excluídos há ≤ 30 dias.
- 🔵 Bug corrigido de passagem: remover membro não apagava a linha `AccountUser` (o `PersistAsync` agora marca as
  removidas).

## 22. Avisos de limite: pendências (spec `specs/avisos-limite/IMPLEMENTACAO.md`)

- 🟡 **Tipo de notificação `account.upgrade_requested`** (app + e-mail para o responsável pela cobrança) precisa ser
  criado no Admin portal (Communications), com o template.
- 🟡 **Exportação:** em vez de link SAS, o arquivo é baixado por um endpoint autorizado da API
  (`GET /accounts/v1/account/{id}/export/{exportId}`, guardado 15 min); gerado na própria requisição (sem job). O limite
  de 1 exportação a cada 10 min é em memória (por réplica).
- 🔵 Meses fora do histórico do plano recusam criar/editar/excluir/restaurar movimentos e importar linhas
  (`16100 HistoryLocked`); o orçamento anual mantém os valores guardados desses meses ao salvar.

## 23. Convites: aviso e resposta do convidado

Implementado: o convite avisa o convidado (e-mail sempre; In-app quando o e-mail é de um usuário cadastrado) pelo
`AccountMemberInviteNoticeDomainEvent` → fila `request-notification`, tipo `account_invite` (template de e-mail já
existente; In-app semeado pela migration `SeedAccountInviteInAppTemplates` do Communications). O convidado vê os
convites em `GET v1/invites/mine` (por user id ou pelo e-mail do login) e responde em
`POST v1/account/{id}/invites/{inviteId}/answer`; um convite por e-mail é ligado ao usuário no aceite/recusa quando o
e-mail do token bate. Kenobi: página `/invites` (menu), aviso no layout e Aceitar/Recusar na própria mensagem do
sino (a `Message` guarda `Type` e `Data` com `invite_id`/`account_id`). Recusar responde 204 (sem os dados da conta).

- 🟡 **Migration do Communications** `20261202140000_MessageTypeAndData` precisa rodar em cada ambiente. Mensagens
  gravadas antes dela não têm `Data`; o sino mostra esses convites num card próprio, com os botões.
- 🔵 **Claim `email` no password grant** (Identity `TokenController`): sem ela `GET v1/invites/mine` só achava
  convites por user id. Vale para tokens emitidos depois da mudança (sair e entrar de novo).

- 🟡 **Fila `request-notification` por ambiente.** O evento leva a chave lógica `RequestNotification`; o Outbox envia
  para `ServiceBus:Queues:RequestNotification:QueueName` (`request-notification-dev` em Development,
  `request-notification` em produção) ou, sem essa chave, para a fila padrão do módulo. Precisa: criar a fila
  `request-notification-dev` no namespace de dev (Communications e Chat em dev também passaram a usá-la) e cadastrar
  no ConfigVault o segredo `accounts-request-notification-send` (SAS só de envio nessa fila). Mensagens que já
  falharam: `UPDATE <schema>.OutboxMessages SET TargetQueue = 'RequestNotification', Attempts = 0, Error = NULL
  WHERE TargetQueue = 'request-notification' AND ProcessedOn IS NULL`.
- 🟡 **`SendCommunicationQueueName` na Function App** (`Andor.Communications.External`): a fila do trigger vem desse
  app setting (`send-communication` em produção; `send-communication-dev` no `local.settings.json`). Sem ele a função
  não inicia.
- 🟡 **`App__PublicUrl` no Accounts** (endereço do Kenobi em cada ambiente). Vazio = link relativo no e-mail, que não
  abre. Desenvolvimento: `http://localhost:3001`.
- 🟡 **Migration do Communications** `20261130120000_SeedAccountInviteInAppTemplates` precisa rodar em cada ambiente
  (habilita `in_app` no `account_invite`). Os textos podem ser ajustados no Admin portal.
- 🟡 **Nível de acesso no e-mail sempre em português** (`<access_level>`: Leitor/Editor/Proprietário): o Accounts não
  sabe o idioma do convidado.
- 🟡 **Aceite pelo e-mail confia na claim `email` do token.** O cadastro confirma o e-mail por código antes de criar o
  login; um usuário criado por outro caminho sem confirmação poderia aceitar convites do e-mail dele.
- 🟡 **Convite ao e-mail de outro membro.** Recusado só para o e-mail do próprio login de quem convida (claim `email`).
  O Accounts não guarda o e-mail dos membros; um convite ao e-mail de outro membro é criado, mas não aparece em
  `/convites` dele nem pode ser aceito. Para recusar na criação, guardar o e-mail no `MemberProfile` (migration).
- 🔵 **Convites antigos** (criados antes deste aviso) não mandam e-mail; aparecem em `/convites` para quem entrar com o
  e-mail convidado. Para avisar, cancelar e convidar de novo.
- 🟡 **Chaves dos avisos do pedido de upgrade e do chat sem `<…>`.** O render do Communications troca o texto exato da
  chave (`<inviter_name>`); `AccountUpgradeRequestedDomainEvent` e o chat mandam `requester`, `link`… sem os sinais, e
  não há template para `account.upgrade_requested`. Conferir os templates quando forem criados.

## 24. Tempo real da conta (AccountHub) ✅ implementado

Substitui o `/ws` antigo do Accounts (sem autenticação, preso ao id de uma linha de cash flow, lista estática numa réplica).
Hub SignalR `/accounts/hubs/account` (JWT em `access_token`); `JoinAccount` exige `transactions.view`. Evento único
`accountChanged(accountId, kinds, byUserId)` sem dados: o cliente invalida o cache e relê por REST. `kinds`: `movements`,
`cashflow`, `categories`, `payment-methods`, `members`, `account`, `budget`.

- Origem: `AccountRealtimeInterceptor` (EF) lê as linhas do Outbox de cada save e avisa logo após o commit (sem esperar
  Outbox/Service Bus); `CashFlowProjectionConsumer` avisa `cashflow` depois de recalcular o saldo.
- 🟡 **Criar no Azure:** com mais de uma réplica do Accounts, colar a connection string do Azure SignalR no segredo
  `accounts-signalr` (pode ser o mesmo recurso do chat). Vazio = SignalR em memória.
- 🔵 Remover `REACT_APP_API_WS` das variáveis de build do kenobi (não é mais lido).

## Suggested order

1. §1–§5 (Category/SubCategory/PaymentMethod update+delete, PaymentMethod kind/credit fields,
   Category avatar/color) — unblocks the screens already built in the first pass.
2. §12 (`IsTemplate` on all three outputs + the update-endpoints' server-side guard) — should land
   together with §1/§2/§5 rather than after, since it changes what "delete" means for a template.
3. §10 and §11's shared gaps (Invite cancel + member name/email/role/remove, now used by both the
   Invite members modal and the Account settings modal) — the "send invite" and "list invites"
   parts already work today.
4. §11's account-specific gaps (update name/currency, delete account, leave account, `Currency` on
   `AccountOutput`, and eventually a per-account `CurrentUserPermissionKey` so the danger-zone card
   can show one button instead of two) — frontend is fully wired and waiting.
5. §6 (Users profile endpoints) — frontend already calls these; currently silently broken.
6. §7 (Avatar upload) — needs a storage decision first.
7. §11's remaining piece, Profile revamp — needs a new sessions/revoke concept designed properly;
   not started on either side yet.
8. §8 (Chat via SignalR) — scheduled for later, not started.
9. §9 — a documentation/cleanup task, no functional urgency.

## 25. Larito: planned movements that realize themselves ✅ implemented

- Per environment: apply the Accounts migration `PlannedAutoRealize` (backfills `AutoRealize` for planned automatic-debit
  movements) and the Communications migration `SeedPlannedMovementNotices` (types `movements-due-soon`,
  `movements-auto-realized`).
- No new domain event or topic subscription: the status change uses the existing edited event; the two notices go straight to the
  `RequestNotification` queue from the job.
- Optional setting `PlannedMovements:RunAtUtc` (default `10:00`, UTC): all accounts use UTC days; per-account time zones are
  not modelled yet.

## 26. Field encryption ✅ implemented, off until the key is set

1. Back up the ConfigVault, then create the secret `data-encryption-key` (32 random bytes in base64: `openssl rand -base64 32`) in the Admin
   portal; it is granted to `accounts` and `chat`. **Keep an offline copy of the value.**
2. Restart accounts and chat: new writes are encrypted and the backfill encrypts the existing text (see the logs "Field encryption: N values").
3. Apply the migrations `EncryptedTextColumns` (Accounts) and `EncryptedMessageText` (Chat) before step 2: they only widen columns.
4. Not covered: the link of a movement to a template subcategory (public ids), amounts and dates, Service Bus/Outbox messages in transit, payment
   method and account names. Key rotation is prepared by the value version but not built.
