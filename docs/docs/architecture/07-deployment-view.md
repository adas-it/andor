# 7. Deployment View

## 7.1 Local — .NET Aspire

`Andor.AppHost` (`Src/Administrations/Aspire/Andor.AppHost/AppHost.cs`) is the single source of
truth for the local topology.

```mermaid
flowchart TB
    Dash["Aspire dashboard<br/>(logs · traces · metrics)"]
    subgraph Host["AppHost (dotnet run)"]
      RP["reverse-proxy :7000 (https, not proxied)"]
      CFG["configurations-service /health"]
      USR["users-api"]
      AST["assets-service /health"]
      ACC["accounts-api /health"]
      COM["communications-api /health"]
      ONB["onboarding-api /health"]
    end
    RP --> CFG & USR & AST & ACC & COM & ONB
    Host -. OTLP .-> Dash
```

- One command: `dotnet run --project Src/Administrations/Aspire/Andor.AppHost/Andor.AppHost.csproj`.
- The proxy has a **fixed** endpoint on port **7000** (`IsProxied = false`); it `WithReference`s and `WaitFor`s every service.
- Each business service has an HTTP health check at `/health`; `users-api` currently has none registered in the AppHost.
- Telemetry flows to the Aspire dashboard via OTLP (`OTEL_EXPORTER_OTLP_ENDPOINT` injected by Aspire).
- Supporting infrastructure (SQL Server, Service Bus emulator/namespace) is supplied by the developer environment / configuration; the devcontainer adds PostgreSQL and Prometheus features for experimentation.

## 7.2 Build & image

One `Dockerfile` builds **every** deployable service; the service is selected by build args.

```mermaid
flowchart LR
    subgraph build["stage: build (sdk:10.0)"]
      R["dotnet restore $PROJECT<br/>(nuget cache mount)"]
      P["dotnet publish -c Release<br/>/p:UseAppHost=false → /app/publish"]
      R --> P
    end
    subgraph final["stage: final (aspnet:10.0)"]
      E["ENV ASPNETCORE_HTTP_PORTS=8080<br/>APP_DLL=$APP_DLL · USER \$APP_UID · EXPOSE 8080"]
      ENT["ENTRYPOINT sh -c 'exec dotnet \$APP_DLL'"]
    end
    P --> E --> ENT
```

```bash
docker build \
  --build-arg PROJECT=Src/Budget/Andor.Accounts.Service/Andor.Accounts.Service.csproj \
  --build-arg APP_DLL=Andor.Accounts.Service.dll \
  -t adait.azurecr.io/accounts-api .
```

| Property | Value |
|---|---|
| Base images | `mcr.microsoft.com/dotnet/sdk:10.0` (build), `mcr.microsoft.com/dotnet/aspnet:10.0` (runtime) |
| Listens on | `8080`, plain HTTP — **TLS terminated by the ingress** |
| Runs as | non-root (`$APP_UID`) |
| Registry | `adait.azurecr.io/<service>` |
| Tags | `sha-<commit>`, `latest` (main), `{{version}}` (on `v*` tags) |

## 7.3 CI/CD pipeline

```mermaid
flowchart LR
    PR["push / PR to main, v* tags"] --> B[".NET workflow (build.yml)<br/>matrix per module:<br/>restore → sonar begin → build → test+coverage → sonar end"]
    B -->|"push to main / v*"| I["build.yml: build-push<br/>one image per changed service<br/>→ ACR → Azure Web App"]
    B -->|"push to main / v*"| F["build.yml: deploy-functions<br/>publish → Azure Function App"]
    D["push under docs/**"] --> DG["docs.yml<br/>mkdocs build --strict → GitHub Pages"]
```

| Workflow | Trigger | Output |
|---|---|---|
| `.github/workflows/build.yml` | push/PR to `main`, `v*` tags | Build, tests and coverage of each changed module, analysed by SonarCloud project `adas-it_andor-<module>`; `CI result` is the aggregate check. On pushes it also publishes the changed service images to ACR, points each Azure Web App at the new image and deploys the changed Function Apps. The modules are listed in `.github/ci-matrix.json`. |
| `.github/workflows/docs.yml` | changes under `docs/**` | MkDocs Material site → GitHub Pages (`https://adas-it.github.io/andor/`). |

## 7.4 Runtime target

| Artifact | Target |
|---|---|
| Service images | Azure Container Registry → Azure Web App for Containers. |
| TLS | Platform ingress / gateway; services speak plain HTTP on `8080`. |
| Configuration | Environment + `appsettings.{Environment}.json`: `ServiceBus:*`, `ApplicationSettings:SmtpConfig` on the Communications Function (`EmailTest` to redirect all mail), `Tenants` connection strings, `OTEL_EXPORTER_OTLP_ENDPOINT`. |
| Database | SQL Server; migrations applied by each service on startup (`app.Apply<Module>MigrationsAsync()`), plus seed steps (e.g. default currency, seeded notification types). |
