# ADR-0011: Microservices monorepo with vertical slices

- **Status:** Accepted
- **Date:** 2026-12
- **Deciders:** Architect (sole maintainer)
- **Supersedes:** [ADR-0001](0001-modular-monolith.md)
- **Relates to:** arc42 [§1](../01-introduction-and-goals.md), [§2](../02-constraints.md), [§4](../04-solution-strategy.md), [§5](../05-building-block-view.md), [§7](../07-deployment-view.md)

## Context

[ADR-0001](0001-modular-monolith.md) originally framed Andor as a **modular monolith**. In practice,
the platform evolved into a set of **independently deployable services** that share a single Git
repository:

- Each bounded context has its own deployable host (`accounts-api`, `users-api`, `users-service`,
  `onboarding-api`, `communications-api` + Azure Function, `subscriptions-api`, `chat-api`,
  `configurations-service`, `assets-service`) fronted by a YARP reverse proxy.
- Each service is built into its own container image (via build args on the shared `Dockerfile`),
  tested and Sonar-gated independently in a per-service CI matrix, and deployed to its own runtime
  target.
- Each service owns its own `DbContext` and database schema ([ADR-0005](0005-schema-per-module-persistence.md)),
  runs its own Akka.NET `ActorSystem` ([ADR-0002](0002-actor-model-for-writes.md)), and communicates
  asynchronously across service boundaries via Transactional Outbox and Azure Service Bus
  ([ADR-0003](0003-transactional-outbox.md), [ADR-0006](0006-consumer-owned-integration-event-types.md)).
- Local development runs the full topology with a single command through `.NET Aspire` (`Andor.AppHost`).

Continuing to call Andor a "modular monolith" misrepresents its actual runtime topology, deployment
model, and failure modes.

## Decision

We classify and evolve Andor as a **microservices monorepo** where each service is structured as a
seven-project **vertical slice** (`Domain`, `Application`, `Contracts`, `Infrastructure`, `Binder`,
`RestApi`, `Service`) inside a single repository.

Boundary enforcement:

- Services share only cross-cutting building blocks under `Src/Shared` / `Foundation.*` and
  centralized tooling (`Directory.Packages.props`, `Andor.ServiceDefaults`, `Dockerfile`).
- A service may **never** reference another service's `Domain`, `Application`, `Infrastructure`, or
  `Contracts` projects directly ([ADR-0006](0006-consumer-owned-integration-event-types.md)).
- Cross-service integration happens exclusively over the network: asynchronously via **integration
  events** (Outbox + Azure Service Bus) or synchronously over **HTTP/REST** through versioned APIs.
- No cross-service database joins or foreign keys.
- CI builds, tests, Sonar-analyses and deploys each service **independently**.

## Options considered

| Option | Pros | Cons |
|---|---|---|
| **Microservices monorepo (chosen)** | Accurately describes the independently deployable services; keeps one-command Aspire dev, atomic cross-cutting Foundation upgrades, and Central Package Management; enables per-service scaling and deployment. | Distributed failure modes (network, eventual consistency); discipline + fitness tests needed to prevent accidental project references across services in the shared solution. |
| Keep "modular monolith" label | No documentation churn. | Misleading for contributors and reviewers; hides real distributed-system concerns (network hops, retries, idempotency, independent deployments). |
| Polyrepo (one repo per service) | Hard repository-level isolation. | Heavy overhead for a small team / single maintainer: Foundation NuGet publishing, duplicated CI, harder local full-stack debugging. |

## Consequences

### Positive

- Documentation matches reality: contributors reason correctly about independent deployments,
  network boundaries, eventual consistency, and per-service scaling.
- Monorepo ergonomics remain intact: single `dotnet run` via Aspire, shared `Foundation.*`,
  centralized dependency versions, and unified docs.
- Each service can be built, tested, scaled, and rolled forward independently.

### Negative / accepted trade-offs

- Because all services live in one solution (`Andor.slnx`), accidental direct project references
  between services are still possible at compile time unless prevented by review and architecture
  tests.
- Operational concerns of distributed systems (retries, idempotency, distributed tracing via
  OpenTelemetry) remain first-class requirements.

### Follow-up

- Add architecture fitness tests (`NetArchTest` / `ArchUnitNET`) per service to enforce layer rules
  and forbid cross-service project references ([arc42 §11, D-6](../11-risks-and-technical-debt.md)).
