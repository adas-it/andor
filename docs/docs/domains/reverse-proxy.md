# API Gateway / Reverse Proxy (YARP)

## Description

**Reverse Proxy** (`Andor.Admin.ReverseProxy.Yarp`, folder `Src/Administrations/ReverseProxy`,
service `reverse-proxy`) is the **single north–south ingress** for every client (Kenobi web app,
Thrawn admin portal, and external MCP clients). Built on **Microsoft YARP**, it terminates client
CORS, applies edge rate limiting on anonymous abuse-prone routes, strips service path prefixes, and
forwards requests to the appropriate downstream microservice.

| Fact | Value |
|---|---|
| Deployable service | `reverse-proxy` (`Andor.Admin.ReverseProxy.Yarp`) |
| Local endpoint (Aspire) | `https://localhost:7000` (fixed, `IsProxied = false`) |
| Service discovery | Aspire service discovery locally; Azure Web App URLs in production (`appsettings.json`) |
| Edge rate limiting | `EdgeRateLimits.cs` (`edge-invite-preview`, `edge-invite-signup`; relaxed locally when `TestSupport__Enabled=true`) |
| Extended timeouts | `accounts_cluster` sets `ActivityTimeout = 00:03:30` to accommodate AI assistant / long-running operations |

## Routing table

Every standard route matches `/<prefix>/{**catch-all}` and applies `PathRemovePrefix: /<prefix>`
before forwarding to the downstream cluster.

| Public prefix / path | Methods | Downstream service | Rate limit / notes |
|---|---|---|---|
| `/identity/{**catch-all}` | All | `user-identity` | OAuth 2.0 / OIDC / RFC 7591 endpoints |
| `/users/{**catch-all}` | All | `user-service` | User profile, preferences, avatars |
| `/accounts/v1/invites/preview` | `POST` | `accounts-api` | Policy `edge-invite-preview` (anonymous invite preview) |
| `/.well-known/oauth-protected-resource` | `GET` | `accounts-api` | No prefix stripped — RFC 9728 root OAuth protected resource metadata for MCP |
| `/.well-known/oauth-protected-resource/accounts/mcp` | `GET` | `accounts-api` | No prefix stripped — RFC 9728 OAuth protected resource metadata for MCP |
| `/accounts/{**catch-all}` | All | `accounts-api` | Budget, movements, categories, Assistant (Lemi), MCP (`ActivityTimeout = 3m30s`) |
| `/assets/{**catch-all}` | All | `assets-service` | Personal assets, valuations, attachments, brokers/holdings |
| `/goals/{**catch-all}` | All | `goals-service` | Financial goals and projects |
| `/tasks/{**catch-all}` | All | `tasks-service` | Financial tasks, plan summaries, calendar, templates |
| `/chat/{**catch-all}` | All (incl. WS) | `chat-api` | Account chat REST + SignalR hub |
| `/subscriptions/{**catch-all}` | All | `subscriptions-api` | Plans, subscriptions, entitlements |
| `/onboarding/v1/onboarding/from-invite` | `POST` | `onboarding-api` | Policy `edge-invite-signup` |
| `/onboarding/{**catch-all}` | All | `onboarding-api` | Anonymous signup flow |
| `/communications/{**catch-all}` | All | `communications-api` | Notification rules, templates, preferences |
| `/vault/{**catch-all}` | All | `configvault-service` | Admin portal access to ConfigVault management API |

## Topology

```mermaid
flowchart LR
    subgraph Clients["External Clients"]
      WEB["Kenobi Web SPA"]
      ADM["Thrawn Admin SPA"]
      MCP["Claude / MCP Client"]
    end

    RP["reverse-proxy (YARP)<br/>CORS · Edge Rate Limits · PathRemovePrefix"]

    subgraph Services["Backend Microservices"]
      IDP["user-identity (/identity)"]
      USV["user-service (/users)"]
      ACC["accounts-api (/accounts, /.well-known)"]
      AST["assets-service (/assets)"]
      GOL["goals-service (/goals)"]
      TSK["tasks-service (/tasks)"]
      CHT["chat-api (/chat + SignalR)"]
      SUB["subscriptions-api (/subscriptions)"]
      ONB["onboarding-api (/onboarding)"]
      COM["communications-api (/communications)"]
      CV["configvault-service (/vault)"]
    end

    WEB & ADM & MCP -->|"HTTPS"| RP
    RP --> IDP & USV & ACC & AST & GOL & TSK & CHT & SUB & ONB & COM & CV
```

!!! note "Startup traffic bypasses the proxy"
    Services do **not** call ConfigVault through `reverse-proxy` during startup. They connect
    directly to `configvault-service` via `ConfigVault:Url` so they can load their secrets before
    Identity and the gateway are ready. The `/vault/*` route exists strictly for the Thrawn Admin
    SPA.
