# dotnet-aci-k8s-lab

ASP.NET Core 8 Catalog API packaged as a container and deployed to a local Kubernetes cluster (kind), with CI that builds the image and validates the manifests.

> **Disclaimer — this is a hands-on lab, not production ownership.**
> It demonstrates practical working knowledge of Docker and Kubernetes on a local cluster. It is **not** evidence of owning or operating production AKS/ACI platforms (multi-node pools, networking/CNI design, RBAC/AAD integration, cost management, on-call, upgrades, etc.). Production concerns that are intentionally out of scope are listed under [Out of scope](#out-of-scope).

## Architecture

Full write-up (trust boundaries, network policy, lab vs production): [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md).

```mermaid
flowchart LR
    client([curl / browser]) -->|catalog.localtest.me:8081| ing[Ingress<br/>ingress-nginx]
    ing --> svc[Service catalog-api<br/>ClusterIP :80]
    svc --> p1[Pod catalog-api<br/>:8080]
    svc --> p2[Pod catalog-api<br/>:8080]
    hpa[HPA 2-5 replicas<br/>cpu 70%] -. scales .-> dep[Deployment]
    dep --- p1 & p2
    cfg[ConfigMap + example Secret] -. envFrom .-> p1 & p2
    p1 & p2 -. optional .-> redis[(Redis cache)]
```

**API endpoints**

| Path | Purpose |
|---|---|
| `GET /health` | Liveness — process is up, no dependency checks |
| `GET /ready` | Readiness — cache (memory or Redis) read/write succeeds |
| `GET /api/products?category=&maxPrice=&page=&pageSize=` | Filtered, paged catalog |
| `GET /api/products/{id}` | Single product (404 if missing) |
| `GET /api/summary` | Inventory/category aggregates |
| `GET /api/info` | Serving host (pod name), environment, cache type |

The catalog is a read-only seed list cached in `IDistributedCache` (in-memory by default; Redis when `ConnectionStrings__Redis` is set). If the cache fails, requests fall back to the seed data instead of erroring.

## Repository layout

```
src/CatalogApi/            ASP.NET Core 8 minimal API (+ Services, Models, Health)
tests/CatalogApi.Tests/    xUnit: CatalogService unit tests + endpoint smoke tests
Dockerfile                 multi-stage: build -> (test) -> runtime (non-root)
docker-compose.yml         API only
docker-compose.redis.yml   override: adds Redis cache
k8s/                       Namespace, ConfigMap, example Secret, Deployment, Service, HPA, PDB, NetworkPolicy, Ingress, kustomization
k8s/optional/              lab-only Redis + its NetworkPolicy
scripts/                   kind-deploy.sh / kind-deploy.ps1 / kind-config.yaml / minikube-notes.md
.github/workflows/ci.yml   tests, image build + container smoke test, kubeconform
```

## Run locally

### Docker Compose

```bash
docker compose up --build                                                  # API only
docker compose -f docker-compose.yml -f docker-compose.redis.yml up --build # API + Redis

curl http://localhost:8080/ready
curl "http://localhost:8080/api/products?category=displays"
curl http://localhost:8080/api/info          # cache: "memory" or "redis"
```

### Without Docker

```bash
dotnet test tests/CatalogApi.Tests
dotnet run --project src/CatalogApi        # prints the listening URL
```

### Kubernetes (kind)

Prereqs: Docker, [kind](https://kind.sigs.k8s.io/), kubectl.

```bash
./scripts/kind-deploy.sh            # bash
./scripts/kind-deploy.ps1           # PowerShell
```

The script creates the cluster, builds and loads `catalog-api:local`, installs ingress-nginx and metrics-server (with `--kubelet-insecure-tls`, lab only), applies `k8s/`, waits for rollout and smoke-tests `/ready`.

Manual equivalent:

```bash
kind create cluster --config scripts/kind-config.yaml
docker build -t catalog-api:local .
kind load docker-image catalog-api:local --name catalog-lab
kubectl apply -k k8s
kubectl -n catalog-lab rollout status deployment/catalog-api
kubectl -n catalog-lab port-forward svc/catalog-api 8080:80   # if not using ingress
```

Useful checks: `kubectl -n catalog-lab get deploy,pods,svc,hpa,ingress`, `kubectl -n catalog-lab describe hpa catalog-api`, repeat `curl .../api/info` to see requests spread across pods. Cleanup: `./scripts/kind-deploy.sh --delete` (or `-Delete`). minikube equivalent: [scripts/minikube-notes.md](scripts/minikube-notes.md).

Optional Redis in-cluster: `kubectl apply -f k8s/optional/` (Redis + its NetworkPolicy), uncomment `ConnectionStrings__Redis` in `k8s/configmap.yaml`, re-apply, then `kubectl -n catalog-lab rollout restart deployment/catalog-api`.

## Design choices worth noting

- **Image:** multi-stage; restore is a separate cached layer; runtime is `aspnet:8.0` running as the built-in non-root `app` user; `--target test` runs the unit tests in Docker.
- **Pod hardening:** `runAsNonRoot`, `readOnlyRootFilesystem` (+ `emptyDir` `/tmp`), all capabilities dropped, `RuntimeDefault` seccomp, namespace labelled for Pod Security `restricted`.
- **Probes:** startup + readiness (`/ready`) + liveness (`/health`); liveness deliberately has no dependency checks so a cache outage causes un-readiness, not restarts.
- **Rollouts:** `maxUnavailable: 0` rolling update; resource requests/limits set (HPA utilisation is relative to the CPU request); `PodDisruptionBudget` keeps one replica during drains.
- **Network policy:** namespace default-deny (ingress + egress), then allow-list: ingress-nginx → API :8080, API → CoreDNS :53, API → Redis :6379. kind's default CNI does not enforce policies — install Calico to see enforcement.
- **Least privilege:** `automountServiceAccountToken: false` (the API never calls the Kubernetes API).
- **Request tracing:** `X-Correlation-ID` propagated/generated and echoed; baseline security headers (`nosniff`, `DENY` framing, CSP).
- **Secrets:** `k8s/secret.example.yaml` holds a dummy value only to show `envFrom` wiring; no real secrets exist in this repo.

## What was verified

Honest status — please read:

| Item | Status |
|---|---|
| API, tests, Dockerfile, compose, K8s manifests, scripts, workflow written | Done |
| Local `dotnet test` | Executed locally (21 tests passing) after fixing a missing `using Xunit` that had kept CI red on `main` |
| Local `docker build`, `kind` deployment, NetworkPolicy enforcement under Calico | **Not executed locally** — run the Compose and kind steps on a machine with Docker |
| Same checks in CI (`dotnet test`, image build + container smoke test on `/ready` `/health`, kubeconform on kustomize output) | Defined in `.github/workflows/ci.yml`; see the PR checks for results |

Run the Compose and kind steps above on a machine with Docker to confirm end-to-end; fix anything CI or a local run surfaces before relying on this.

## Out of scope

Production AKS/ACI provisioning (Terraform/Bicep), image registry push (ACR) and signing, image vulnerability scanning policy, CNI-level policy enforcement testing, TLS/cert-manager, Key Vault integration / workload identity, persistent state (the API has no database), observability stack, multi-environment overlays, GitOps.

## Skills evidence map (senior cloud software engineer roles)

| JD theme | Where this repo shows it | Level of evidence |
|---|---|---|
| Containers (Docker) | Multi-stage `Dockerfile`, non-root runtime, `.dockerignore`, Compose with Redis override | Practical, hands-on |
| Kubernetes | Deployment, Service, ConfigMap, Secret, HPA, Ingress, probes, security context, kustomize, kind scripts | Practical lab experience on local kind; **not** production AKS ownership |
| .NET / C# backend | ASP.NET Core 8 minimal API, DI, health checks, distributed cache with graceful degradation | Practical |
| CI/CD | GitHub Actions: tests, build-only image with smoke test, manifest validation (no secrets) | Practical |
| Testing | xUnit service tests (filtering, paging, aggregation, cache-failure fallback) + endpoint tests | Practical |
| Azure (ACI/AKS) | Image and manifests are portable to AKS/ACI, but no Azure deployment is included here | Conceptual only |

## Portfolio map

This repo is one of ten **portfolio labs for senior cloud / platform roles** (.NET 8, Azure, platform engineering).
Each lab is deliberately scoped and lists its limits; none claims to be a production system.

| Pack | Repo | Focus |
|---|---|---|
| Cloud engineering | [azure-orders-microservice](https://github.com/smarudya/azure-orders-microservice) | Orders API, transactional outbox, Service Bus, problem details |
| Cloud engineering | [dotnet-aci-k8s-lab](https://github.com/smarudya/dotnet-aci-k8s-lab) | Hardened container, Kubernetes probes, HPA, PDB, network policy |
| Cloud engineering | [iac-azure-bicep-terraform](https://github.com/smarudya/iac-azure-bicep-terraform) | Bicep + Terraform, naming and cost-tag conventions, mock-provider tests |
| Cloud engineering | [cloud-observability-demo](https://github.com/smarudya/cloud-observability-demo) | OpenTelemetry, KQL, SLIs/SLOs, burn-rate alerts, incident runbook |
| Cloud engineering | [ai-assist-api-azure](https://github.com/smarudya/ai-assist-api-azure) | Azure OpenAI assist API, per-client rate limits, request size limits |
| Institutional | [entra-oidc-secure-api](https://github.com/smarudya/entra-oidc-secure-api) | Entra ID / OIDC resource server, exact-scope policies, JWKS |
| Institutional | [multi-tenant-saas-dotnet](https://github.com/smarudya/multi-tenant-saas-dotnet) | Tenant isolation, per-tenant quotas and rate limits |
| Institutional | [event-payments-saga](https://github.com/smarudya/event-payments-saga) | Idempotent payments, saga + compensation, outbox, audit |
| Institutional | [gdpr-data-residency-lab](https://github.com/smarudya/gdpr-data-residency-lab) | Fail-closed data residency, PII log redaction |
| Institutional | [platform-golden-path](https://github.com/smarudya/platform-golden-path) | Service template, shared HTTP baseline (ADR-0002), CODEOWNERS |

Every ASP.NET Core API in the portfolio follows the same HTTP baseline: `X-Correlation-ID`, security headers,
RFC 7807 problem details and `/health` + `/ready` probes
([ADR-0002](https://github.com/smarudya/platform-golden-path/blob/main/docs/adr/0002-service-baseline.md)).
