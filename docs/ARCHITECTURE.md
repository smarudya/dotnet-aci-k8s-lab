# Architecture — dotnet-aci-k8s-lab

> Portfolio lab for senior cloud / platform roles. Local kind cluster only; not production AKS ownership.

## 1. Context

A stateless ASP.NET Core 8 Catalog API packaged as a hardened container and run on Kubernetes,
to demonstrate workload-level platform practices: probes, autoscaling, disruption budgets, pod security and network segmentation.

## 2. Containers / components (C4-lite)

```mermaid
flowchart LR
    subgraph Edge[Trust boundary: cluster edge]
        Ing[ingress-nginx<br/>ns: ingress-nginx]
    end
    subgraph NS[Trust boundary: namespace catalog-lab<br/>PSS restricted + default-deny NetworkPolicy]
        Svc[Service catalog-api :80]
        P1[Pod catalog-api :8080]
        P2[Pod catalog-api :8080]
        Redis[(optional Redis :6379)]
    end
    DNS[CoreDNS<br/>ns: kube-system]
    Client([client]) --> Ing --> Svc --> P1 & P2
    P1 & P2 -.->|allowed egress| Redis
    P1 & P2 -.->|allowed egress 53| DNS
```

| Object | Purpose |
|---|---|
| `deployment.yaml` | 2 replicas, `maxUnavailable: 0`, requests/limits, startup/readiness/liveness probes, non-root, read-only FS, no SA token |
| `hpa.yaml` | 2–5 replicas at 70 % CPU of the request |
| `pdb.yaml` | `minAvailable: 1` during voluntary disruptions |
| `networkpolicy.yaml` | default-deny ingress+egress; allow ingress from ingress-nginx + same namespace on 8080; allow egress to DNS and Redis |
| `optional/redis-networkpolicy.yaml` | only catalog-api pods may reach Redis |

## 3. Trust boundaries

| Boundary | Control in lab | Production equivalent (not here) |
|---|---|---|
| Internet → cluster | ingress-nginx, `proxy-body-size: 1m` | Azure Application Gateway / Front Door + WAF, TLS via cert-manager |
| Pod ↔ pod | NetworkPolicy default-deny + allow-list | Same, enforced by Azure CNI / Cilium; policy tests in CI |
| Pod → Kubernetes API | `automountServiceAccountToken: false` | Workload identity only where needed, scoped RBAC |
| Container runtime | PSS `restricted`, non-root, caps dropped, seccomp | + image signing, admission policy (Kyverno/Gatekeeper) |
| Secrets | example Secret with dummy value only | Key Vault CSI driver + workload identity |

**Enforcement caveat:** kind's default CNI (kindnet) does not enforce NetworkPolicy. The manifests are validated by kubeconform
in CI; to observe enforcement, create the cluster with `disableDefaultCNI: true` and install Calico.

## 4. Observability

- `/health` liveness (no dependency checks) vs `/ready` readiness (cache read/write) — a cache outage removes the pod from rotation, it does not restart it.
- Every response carries `X-Correlation-ID` (inbound value if safe, else generated) and the id is in the log scope.
- `/api/info` shows the serving pod, for demonstrating Service load balancing.

## 5. Lab vs production

| Area | Lab | Production |
|---|---|---|
| Cluster | kind, single node | AKS, multiple node pools, zones, upgrade cadence |
| Images | built locally, `kind load` | ACR, signed, scanned, pinned by digest |
| Config | Kustomize base only | overlays per environment, GitOps (Flux/Argo CD) |
| Secrets | dummy example | Key Vault CSI + workload identity |
| Observability | probes + correlation id | Container Insights / Prometheus, SLO alerts |
