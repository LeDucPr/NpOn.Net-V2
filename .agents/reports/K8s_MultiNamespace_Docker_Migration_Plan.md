# K8s Multi-Namespace Architecture & Docker-to-k3s Zero-Loss Migration Blueprint (NpOn.Net-V2)

> **Scope:** Read-only reconnaissance & architecture blueprint for migrating standalone Docker workloads and consolidating the live single-namespace `npon-v2` Rancher k3s cluster into a production-grade **multi-namespace** Kubernetes topology modeled on proven patterns from `D:\LeDucPr\facare-aiot-backend`.
> **Generated:** 2026-12-11 | **Author:** `infra-scout` | **Target Repo:** `d:\LeDucPr\NpOn.Net-V2\Kubernetes\`

---

## 1. Executive Summary & Critical Findings

1. **CRITICAL DATA-SAFETY DISCOVERY (Do NOT Blindly Overwrite k3s from Docker!):**
   - Live k3s `npon-v2/postgres-0` **ALREADY holds newer and strictly larger data** than Docker `postgres_db` for core NpOn databases:
     - `account`: k3s has **20,689** accounts / **176,636** logins (latest `2026-12-07 22:57`) vs Docker **20,682** accounts / **176,612** logins (latest `2026-11-27`).
     - `general`: k3s has **360** `fld_query_master` / **133** `tblmaster` (latest `2026-12-07 21:58`) vs Docker **349** / **130** (latest `2026-02-27`).
   - Live k3s `npon-v2/clickhouse-0` has **23,122** active `np_on_db.system_log` rows (through `2026-12-10 17:43`) vs Docker `clickhouse_db` which only has **24** old test rows (`2026-05`–`2026-06`) + **11** `saga_m3_reconcile_live` rows.
   - **Docker-only data requiring migration to k3s**:
     - Docker Postgres extra DBs: `meme` (`youtube_videos`: **9,789** rows), `radenblazor` (**27** rows across 14 tables), `saga_verify` (**19** rows), plus `account.saga_m3_reconcile_live` (**10** rows).
     - Docker MySQL (`mysql_db`): `np_on_db` (**49** rows across 10 Saga/probe tables).
     - Docker MongoDB (`mongodb_db`): `np_on_db` (**32** docs across 8 non-empty Saga/probe collections; 35 empty stress collections).
     - Docker ScyllaDB (`scylla-node1..3`): keyspace `scarlight` (**~9,393** `acc_srv_account` partitions, **~9,382** `acc_srv_account_address` partitions, **~6,685** phone index entries). **Blocker diagnosed:** `scylla-node2` & `scylla-node3` are crashing on startup due to WSL2 `fs.aio-max-nr` exhaustion (`< 66563`), leaving only `scylla-node1` (`172.18.0.11`) `UN` while `scarlight` expects `DataCenter1:1, DataCenter2:1`.
2. **Root Cause of Live `alertmanager` `CrashLoopBackOff` (318 restarts in `npon-v2`):**
   - `deploy/alertmanager` mounts `configMap: monitoring-prometheus-config` with `subPath: alertmanager.yml` to `/etc/alertmanager/config.yml`.
   - In the live cluster (deployed from `Kubernetes/rancher-npon-v2-stack.yaml`), `monitoring-prometheus-config` **only contains key `prometheus.yml`** and is **missing `alertmanager.yml`**. Kubelet therefore creates an empty directory at `/etc/alertmanager/config.yml`, causing Alertmanager to crash with: `err="read /etc/alertmanager/config.yml: is a directory"`.
3. **Broken Dashboard SQL & Observability Gaps in `NpOn.Net-V2/Kubernetes/`:**
   - `monitoring-stack.yaml` queries non-existent columns `minute_bucket` and `log_count` on `np_on_db.mv_system_log_1m_stats` (actual columns in ClickHouse are **`bucket_minute`** and **`total_count`**).
   - `np_on_db.system_log` uses `ENGINE = ReplacingMergeTree(created_at)`, yet neither `NpOn` nor `facare` currently appends `FINAL` — risking duplicate rows on at-least-once Kafka/RabbitMQ/Saga retries before background merges complete.
   - Live Prometheus scrapes only **3 targets** (`prometheus`, `redpanda:9644`, `tracker-service:40013`) — missing `sso-controller`, `account-service`, `general-service`, `clickhouse:9363`, `rabbitmq:15692`, and `scylla:9180`.
   - Live `nponv2` namespace (age 277d) is an empty legacy orphan (`kube-root-ca.crt` only) and can be deleted during cleanup.

---

## 2. Proven Infrastructure Patterns from `facare-aiot-backend`

Analysis of `D:\LeDucPr\facare-aiot-backend\Kubernetes\` and `D:\LeDucPr\facare-aiot-backend\KubernetesInfra\` reveals 10 battle-tested patterns to adopt in `NpOn.Net-V2`:

| # | Proven Pattern in `facare-aiot-backend` | Reference Path in `facare` | Gap in Current `NpOn.Net-V2/Kubernetes/` | Action for `NpOn.Net-V2` |
|---|---|---|---|---|
| 1 | **Clean Infra vs App Separation + Kustomize Overlays** | `Kubernetes/{base,overlays/{dev,product,local}}` & `KubernetesInfra/{dev,product}` | Everything dumped into 1 monolithic `npon-v2` namespace (`rancher-npon-v2-stack.yaml` diverged from `Kubernetes/00..05`) | Split into 4 dedicated namespaces + Kustomize `base/` & `overlays/{local,prod}` |
| 2 | **Explicit FQDN Cross-Service DNS** | `<svc>.<ns>.svc.cluster.local:<port>` across Prometheus, Loki, Promtail, Grafana, ClickHouse, RabbitMQ | Hardcoded single-namespace `*.npon-v2.svc.cluster.local` + Envoy loopback `127.0.0.1:1500x` | Standardize all cross-namespace URLs to `<svc>.<ns>.svc.cluster.local` |
| 3 | **Strict Exposure Discipline (`LoadBalancer` vs `ClusterIP` vs `NodePort`)** | Gateways = `LoadBalancer` (avoids 30000-32767 NodePort limit); Prod DBs/Monitoring = `ClusterIP`; Dev UIs = `NodePort` (`30300`/`30900`/`30903`) | `monitoring-stack.yaml` sets Grafana LB `:3001` (collides with Docker!) while live stack uses LB `:3000`, `:9090`, `:8001` | Establish collision-free Public LB vs Internal ClusterIP matrix (Section 5) |
| 4 | **Dedicated Alertmanager ConfigMap + Readiness Probe** | `KubernetesInfra/dev/05-alertmanager.yaml` (`alertmanager-config-dev` + `/-/ready`) | Shared `monitoring-prometheus-config` missing `alertmanager.yml` -> CrashLoopBackOff; no readinessProbe | Separate `alertmanager-config` ConfigMap + `/-/ready` probe |
| 5 | **ClickHouse Auto-Init SQL + Prometheus Exporter `:9363` + Pinned Tag** | `KubernetesInfra/dev/03-clickhouse.yaml` (`24.8-alpine`, `01-init-tables.sql`, `prometheus.xml` on `:9363`) | `01-databases/clickhouse.yaml` uses `:latest`, has no init SQL, no `:9363` exporter, and bundles duplicate `clickhouse-grafana` | Remove `clickhouse-grafana`; add `01-init-tables.sql` & `:9363` exporter; pin `24.8-alpine` |
| 6 | **RabbitMQ Prometheus Plugin (`:15692`)** | `KubernetesInfra/dev/02-rabbitmq.yaml` (`enabled_plugins: [rabbitmq_management,rabbitmq_prometheus].` + `rabbitmq-metrics` ClusterIP) | `02-cache-messaging/rabbitmq.yaml` does not enable `rabbitmq_prometheus` or expose `:15692` | Mount `enabled_plugins` ConfigMap + expose `:15692` for Prometheus |
| 7 | **Full-Fleet Prometheus Scrape + Delta Drop Alerts** | `KubernetesInfra/dev/04-prometheus.yaml` (scrapes all gateways, microservices, Tracker, ClickHouse, RabbitMQ; `increase(...[5m]) > 0`, `ServiceDown`, `ClickHouseDisabled`) | Live Prometheus scrapes only 3 jobs; `monitoring-stack.yaml` uses wrong port `40003` (gRPC) instead of `40013` and cumulative `> 0` drop alert | Scrape all NpOn apps + ClickHouse `:9363` + RabbitMQ `:15692` + Redpanda `:9644` + Scylla `:9180`; fix alert PromQL |
| 8 | **Promtail CRI Pipeline + Pod/Container Regex Labels + Tolerations** | `KubernetesInfra/dev/07-promtail.yaml` (`cri: {}`, regex extracting `pod`/`container`, `tolerations: [{operator: Exists}]`) | `monitoring-stack.yaml` lacks CRI parser, regex label extraction, and tolerations; Loki retention only 24h | Add CRI + multi-namespace regex (`namespace`, `pod`, `container`), tolerations, Loki 72h/168h retention |
| 9 | **Grafana Dual-Dashboard Trace Explorer + Loki Cross-Link + Home Dashboard** | `KubernetesInfra/dev/08-grafana.yaml` (`GF_DASHBOARDS_DEFAULT_HOME_DASHBOARD_PATH`, Trace Explorer + Loki Pod Logs, clickable `request_id`/`trace_id` data links, P95 slowest actions, Slow >= 2s) | Single basic dashboard with broken MV column names (`minute_bucket`), no `trace_id`/`account_id`/`search` filter boxes, no Loki dashboard | Upgrade to dual linked dashboards (`Trace & Saga Explorer` + `Pod & Infra Logs`) + ClickHouse `FINAL` |
| 10 | **PVC Permission Hygiene & Pinned Images** | `securityContext.runAsUser: 0` on Prometheus/Loki/Grafana (or `initContainer chown 472:472`), pinned versions (`v2.51.0`, `2.9.5`, `10.3.5`) | Mix of `:latest` images; `rancher-npon-v2-stack.yaml` uses `imagePullPolicy: Never` for local builds | Pin all infra tags; keep `initContainer` chown for non-root Grafana (`472:472`) |

---

## 3. Complete Host Docker & Live Rancher k3s Inventory

### 3.1 Standalone Docker Containers & Data Audit

> **Host Port Ownership Note:** `netstat -ano` confirms **PID 5860 (Rancher Desktop / k3s `svclb`)** holds `80, 443, 3000, 8001, 9090, 14023, 15023`, while **PID 89292 (Docker Desktop)** holds `3001, 3306, 5050, 5432, 5672, 6379, 8080, 8081, 8083, 8123, 9000, 9042..9044, 15672, 27017`.

| Container Name | Status | Host Ports | Volume(s) | Databases / Keyspaces / Contents (Exact Counts) | Migration Action |
|---|---|---|---|---|---|
| **`postgres_db`** | Up | `5432` | `postgres_shared_data` | `account` (244 MB: **20,682** accounts, **176,612** logins, **20,749** info, **20,712** addr, **15,186** mapping, **116** groups, **79** grp_perm, **40** menu, **4** perm, `saga_m3_reconcile_live`=**10**, `saga_outbox`=**2**, `saga_entity_audit`=**2**); `general` (8.7 MB: **349** `fld_query_master`, **130** `tblmaster`, **13** `generic_formula`, **4** `formula_config`); **`meme`** (14 MB: `youtube_videos`=**9,789**); **`radenblazor`** (8.5 MB: **27** rows across 14 tables); **`saga_verify`** (10 MB: **19** rows across 13 tables) | **DO NOT overwrite k3s `account`/`general`!** Migrate ONLY `meme`, `radenblazor`, `saga_verify` (+ optional `saga_m3_reconcile_live`) into k3s Postgres |
| **`clickhouse_db`** | Up | `8123`, `9000` | `clickhouse_shared_data` | `np_on_db.system_log` (**24** old rows from `2026-05`–`2026-06`), `np_on_db.saga_m3_reconcile_live` (**11** rows) | **DO NOT overwrite k3s `system_log` (23,122 live rows)!** Optionally copy `saga_m3_reconcile_live` (11 rows) + archive 24 old rows |
| **`mysql_db`** | Up | `3306` | `mysql_shared_data` | `np_on_db` (10 tables, **49** total rows: `adv_probe_m3_mysql_occ`=15, `saga_m3_reconcile_live`=10, `saga_m3_mysql_ins_race`=8, `adv_probe_mysql`=7, `adv_probe_m3_mysql_noocc`=3, `saga_outbox`=2, 4 tables with 1 row each) | **Migrate** full `np_on_db` via `mysqldump` to `npon-data/mysql-0` |
| **`mongodb_db`** | Up | `27017` | `mongodb_shared_data` | `np_on_db` (1.43 MB; 43 collections: **32** docs across 8 active Saga/probe collections — `adv_probe_m3_mongo`=11, `saga_m3_reconcile_live`=10, `saga_m3_mongo_midflight_race`=3, `t5_mongo_enum_probe`=3, `adv_probe_m3_mongo_rs`=2, `saga_m3_mongo_ignore`=1, `saga_t5_mongo_enum`=1, `saga_m3_live_entity`=1; plus 35 empty `udal_mongo_stress_*` collections) | **Migrate** `np_on_db` (excluding empty stress collections) via `mongodump`/`mongorestore` to `npon-data/mongodb-0` |
| **`scylla-node1`** | Up (`UN`) | `9042`, `7000-7001`, `7199`, `9100`, `9160`, `9180`, `10000` | `scylla_data_node1` | Keyspace `scarlight` (RF: `DataCenter1:1, DataCenter2:1`, 12 tables; Load **2.99 MB**): `acc_srv_account` (~**9,393** partitions, 994 KB), `acc_srv_account_address` (~**9,382** partitions, 847 KB), `idx_acc_phone_number_index` (~**6,685** partitions, 431 KB), 9 empty tables (`test_all_types`, etc.) | **Fix `fs.aio-max-nr` first**, recover `node2/node3` or alter keyspace RF/use `LOCAL_ONE`, export schema + data to `npon-data/scylla-0` |
| **`scylla-node2`, `scylla-node3`** | Up (scylla proc FATAL/`DN`) | `9043/9044`, `7002..7005`, `7200..7201`, `9101..9102`, `9161..9162`, `9181..9182` | `scylla_data_node2`, `scylla_data_node3` | Scylla daemon exited status 1 (`fs.aio-max-nr < 66563`) | Fix WSL2 `fs.aio-max-nr=1048576` before draining/migrating; retire after k3s Scylla verified |
| **`dragonfly_main`** | Up | `6379` | `dragonfly_dragonfly_data` | `db0`: **1 key** (`AccountPermissionService.CatalogVersion`, ephemeral cache) | **No migration needed** (k3s `dragonfly-0` already holds the same key) |
| **`rabbitmq_broker`** | Up | `5672`, `15672` | `rabbitmq_rabbitmq_data` | vhost `/`: **0 messages**; ~100+ leftover empty `NpOn.SagaStress.*` test queues/exchanges + `NpOn.AccountService`/`NpOn_V2.AccountService` exchanges | **No data migration needed** (k3s `rabbitmq-0` already has live `AccountSaveLoginEvent`/`LogoutEvent` queues with active consumers) |
| **`grafana_dashboard`** | Up | `3001` | `grafana_shared_data` | `grafana.db` (1.4 MB): **0 dashboards, 0 datasources** (API `[]` verified with `npon_grafana:npon_grafana_pass`) | **No migration needed** — retire after cutover |
| **`pgadmin4_container`**, **`phpmyadmin_ui`**, **`mongo_express_ui`**, **`dragonfly_ui`** | Up | `5050`, `8080`, `8081`, `8083` | `*_shared_data` / `*_ui_data` | Stateless/UI tools (optional pgAdmin saved server list in `pgadmin_shared_data`) | Optional k3s ClusterIP + `port-forward` (or keep stopped until needed) |
| **`clouflare-cf_node-1..5`** | Up (healthy) | internal `1080` | anonymous | Cloudflare WARP proxy nodes (`nginx_balancer` exited) | Optional `npon-edge` namespace if still required; otherwise retire |
| **`redpanda`**, **`redpanda-console`**, **`prometheus`**, **`grafana`**, **`sso`**, **`generalservice`**, **`accountservice`**, **`npon_verify_*`**, **`9router`** | Exited | `9092`, `19092`, `8001`, `9090`, `3000`, `14023`, `40000`, `40004`, `19042`, `25672` | legacy volumes (`redpanda_kafka_*`, `elasticsearch_*`, `redis_*`, `multiranchers_*`, `9router_*`) | Stopped legacy containers already superseded by k3s `npon-v2` | Archive/prune after migration verification |

### 3.2 Live Rancher k3s Cluster State (`kubectl` Audit)

- **Namespaces:** `default`, `kube-system`, `kube-public`, `kube-node-lease`, **`npon-v2`** (Active, 3d2h — hosts entire stack), **`nponv2`** (Active, 277d — **EMPTY**, delete during cleanup).
- **Running Workloads in `npon-v2` (15 Ready, 1 CrashLoopBackOff, 1 Completed Job):**
  - **StatefulSets (6):** `postgres-0` (20Gi PVC), `clickhouse-0` (20Gi PVC), `dragonfly-0` (5Gi PVC), `rabbitmq-0` (5Gi PVC), `redpanda-0` (10Gi PVC), `loki-0` (10Gi PVC).
  - **Deployments (8):** `sso-controller` (LB `14023/15023`), `account-service` (ClusterIP `40004`), `general-service` (ClusterIP `40000`), `tracker-service` (ClusterIP `40003/40013`), `grafana` (LB `3000`), `prometheus` (LB `9090`), `redpanda-console` (LB `8001`), **`alertmanager`** (**0/1 CrashLoopBackOff, 318 restarts**).
  - **DaemonSet (1):** `promtail` (1/1 Running).
- **Live Data Inside k3s `npon-v2` (MUST BE PRESERVED!):**
  - `postgres-0`:
    - `account` (217 MB, latest `2026-12-07 22:57`): `acc_srv_account`=**20,689**, `acc_srv_account_address`=**23,533**, `acc_srv_account_group`=**3,213**, `acc_srv_account_group_permission_controller`=**79**, `acc_srv_account_info`=**24,998**, `acc_srv_account_login`=**176,636**, `acc_srv_account_mapping`=**15,186**, `acc_srv_account_menu`=**40**, `acc_srv_account_permission_controller`=**4**, `acc_srv_account_permission_exception`=**1**, `saga_entity_audit`=**2**, `saga_outbox`=**2**.
    - `general` (8.6 MB, latest `2026-12-07 21:58`): `fld_query_master`=**360**, `tblmaster`=**133**, `generic_formula`=**13**, `formula_config`=**4**.
    - `np_on_db` (7.5 MB, empty schema).
  - `clickhouse-0`:
    - `np_on_db.system_log` (`ReplacingMergeTree(created_at)`): **23,122** rows (`FINAL` = 23,122; 13,309 unique `trace_id`; `SSO`: 22,811 normal / 303 warning / 8 error; range `2026-12-07` to `2026-12-10`).
    - `np_on_db.mv_system_log_1m_stats` (`SummingMergeTree`, columns `bucket_minute`, `severity_bucket`, `service_name`, `category`, `total_count`, `error_count`, `warning_count`, `total_duration_ms`): **231** rows.
  - `redpanda-0`: 4 topics (`NpOn_V2.AccountService`, `npon.logs.error`, `npon.logs.warning`, `npon.logs.normal` — 1 partition each, SCRAM-SHA-256 auth via `redpanda-secret`: `REDPANDA_ADMIN_USER`/`REDPANDA_ADMIN_PASSWORD`).
  - `rabbitmq-0`: 4 queues (`AccountSaveLoginEvent` + `.dlq`, `AccountSaveLogoutEvent` + `.dlq`, 0 messages, 1 active consumer each).
  - `dragonfly-0`: 1 key (`AccountPermissionService.CatalogVersion`, password in `dragonfly-secret` key `REDIS_PASSWORD`).
  - `grafana`: `grafana-secret` verified (`GF_SECURITY_ADMIN_USER=npon_grafana`, `GF_SECURITY_ADMIN_PASSWORD=npon_grafana_pass`), 1 provisioned dashboard (`npon-tracker-logs`).

---

## 4. Target Multi-Namespace Architecture (Rancher k3s)

Following `facare-aiot-backend`'s separation of stateful data, messaging, observability, and application workloads, replace the monolithic `npon-v2` namespace with **4 purpose-isolated namespaces** (plus an optional `npon-edge` namespace if Cloudflare WARP/Nginx is retained):

```mermaid
flowchart LR
    Client["Client / Web / Mobile / Dev Tools"]
    subgraph NS_APPS["Namespace: npon-apps"]
        SSO["sso-controller\n(LB :14023 HTTP, :15023 gRPC)"]
        ACC["account-service\n(ClusterIP :40004, /metrics :40104)"]
        GEN["general-service\n(ClusterIP :40000, /metrics :40100)"]
        TRK["tracker-service\n(ClusterIP :40003 gRPC, :40013 /metrics)"]
        MIG["migration-service (optional)\n(ClusterIP :40005)"]
    end

    subgraph NS_DATA["Namespace: npon-data (Stateful DBs)"]
        PG["postgres\n(:5432)"]
        CH["clickhouse\n(:8123/:9000/:9363)"]
        SCY["scylla\n(:9042/:9180)"]
        MY["mysql\n(:3306)"]
        MG["mongodb\n(:27017)"]
    end

    subgraph NS_MSG["Namespace: npon-messaging (Cache & Brokers)"]
        DF["dragonfly\n(:6379)"]
        RMQ["rabbitmq\n(:5672/:15672/:15692)"]
        RP["redpanda + console\n(:9092/:9644 | LB :8001)"]
    end

    subgraph NS_OBS["Namespace: npon-observability"]
        PROM["prometheus\n(LB :9090)"]
        AM["alertmanager\n(ClusterIP :9093)"]
        LOKI["loki\n(ClusterIP :3100)"]
        PT["promtail DaemonSet\n(scrapes npon-* pods)"]
        GRAF["grafana\n(LB :3000)"]
    end

    Client -->|"HTTP/gRPC"| SSO
    SSO -->|"gRPC"| ACC
    SSO -->|"gRPC"| GEN
    SSO -.->|"Async Log"| TRK
    ACC -->|"gRPC"| GEN
    ACC --> PG
    GEN --> PG
    ACC --> DF
    GEN --> DF
    ACC --> RMQ
    TRK --> CH
    TRK --> RP
    MIG --> PG
    MIG --> SCY
    PROM -->|"scrape /metrics"| TRK
    PROM -->|"scrape /metrics"| SSO
    PROM -->|"scrape /metrics"| ACC
    PROM -->|"scrape /metrics"| GEN
    PROM -->|"scrape :9363"| CH
    PROM -->|"scrape :15692"| RMQ
    PROM -->|"scrape :9644"| RP
    PROM -->|"scrape :9180"| SCY
    PROM --> AM
    PT --> LOKI
    GRAF --> PROM
    GRAF --> LOKI
    GRAF --> CH
```

### 4.1 Namespace Responsibilities & Kustomize Directory Layout

Mirroring `facare`'s `Kubernetes/` + `KubernetesInfra/` split:

```text
Kubernetes/
├── 00-namespaces/
│   └── namespaces.yaml                  # npon-data, npon-messaging, npon-observability, npon-apps (+ ResourceQuotas/Labels)
├── 01-npon-data/                        # namespace: npon-data
│   ├── kustomization.yaml
│   ├── postgres.yaml                    # StatefulSet (20Gi) + optional ClusterIP pgadmin
│   ├── clickhouse.yaml                  # StatefulSet (20Gi, 24.8-alpine) + 01-init-tables.sql + prometheus.xml (:9363)
│   ├── scylladb.yaml                    # Single-node dev (or 3-node prod) StatefulSet (20Gi) + :9180 metrics
│   ├── mysql.yaml                       # StatefulSet (10Gi) + optional ClusterIP phpmyadmin
│   └── mongodb.yaml                     # StatefulSet (10Gi) + optional ClusterIP mongo-express
├── 02-npon-messaging/                   # namespace: npon-messaging
│   ├── kustomization.yaml
│   ├── dragonfly.yaml                   # StatefulSet (5Gi)
│   ├── rabbitmq.yaml                    # StatefulSet (5Gi) + enabled_plugins (rabbitmq_prometheus :15692)
│   └── redpanda-kafka.yaml              # StatefulSet (10Gi) + SASL init Job + redpanda-console
├── 03-npon-observability/               # namespace: npon-observability
│   ├── kustomization.yaml
│   ├── prometheus.yaml                  # ConfigMap + Alert Rules + PVC (10Gi) + Deployment + Service
│   ├── alertmanager.yaml                # Dedicated alertmanager-config ConfigMap + Deployment + readinessProbe
│   ├── loki.yaml                        # StatefulSet (10Gi, retention 72h dev / 168h prod)
│   ├── promtail.yaml                    # DaemonSet (CRI + regex namespace/pod/container for npon-*)
│   └── grafana.yaml                     # Datasources + Dual Dashboards (Trace/Saga Explorer + Loki) + Default Home
├── 04-npon-apps/                        # namespace: npon-apps
│   ├── kustomization.yaml
│   ├── common-config-secret.yaml        # npon-common-config + npon-interservice-secret (cross-ns FQDNs)
│   ├── sso-controller.yaml
│   ├── account-service.yaml
│   ├── general-service.yaml
│   └── tracker-service.yaml
└── 05-network-policies/                 # Optional Zero-Trust NetworkPolicies (apply after cutover verified)
    └── netpol-npon.yaml
```

### 4.2 Exact Cross-Namespace FQDN DNS Wiring

All cross-namespace service references **MUST** use full Kubernetes DNS `<service>.<namespace>.svc.cluster.local:<port>`:

| Consumer (`namespace`) | Target Service | Exact Cross-Namespace FQDN / Connection String |
|---|---|---|
| `npon-apps/*` | PostgreSQL | `Host=postgres.npon-data.svc.cluster.local;Port=5432;Database={account\|general};Username=postgres;Password=...` |
| `npon-apps/tracker-service` | ClickHouse | `Host=clickhouse.npon-data.svc.cluster.local;Port=8123;User=default;Password=...;Database=np_on_db;` |
| `npon-apps/migration-service` | ScyllaDB | `scylla.npon-data.svc.cluster.local:9042` |
| `npon-apps/*` (Saga/tests) | MySQL / MongoDB | `mysql.npon-data.svc.cluster.local:3306` / `mongodb://admin:***@mongodb.npon-data.svc.cluster.local:27017/np_on_db?authSource=admin` |
| `npon-apps/*` | Dragonfly (Redis) | `dragonfly.npon-messaging.svc.cluster.local:6379,user=default,password=...` |
| `npon-apps/account-service` | RabbitMQ | `amqp://rabbitmq:***@rabbitmq.npon-messaging.svc.cluster.local:5672/` |
| `npon-apps/tracker-service` | Redpanda Kafka | `redpanda.npon-messaging.svc.cluster.local:9092` (SCRAM-SHA-256) |
| `npon-apps/*` | Internal gRPC | `http://general-service.npon-apps.svc.cluster.local:40000`, `http://account-service.npon-apps.svc.cluster.local:40004`, `http://tracker-service.npon-apps.svc.cluster.local:40003` |
| `npon-observability/prometheus` | Alertmanager | `alertmanager.npon-observability.svc.cluster.local:9093` |
| `npon-observability/prometheus` | Scrape Targets | `tracker-service.npon-apps.svc.cluster.local:40013`, `sso-controller.npon-apps.svc.cluster.local:14023`, `account-service.npon-apps.svc.cluster.local:40104`, `general-service.npon-apps.svc.cluster.local:40100`, `clickhouse.npon-data.svc.cluster.local:9363`, `scylla.npon-data.svc.cluster.local:9180`, `rabbitmq-metrics.npon-messaging.svc.cluster.local:15692`, `redpanda.npon-messaging.svc.cluster.local:9644` |
| `npon-observability/grafana` | Datasources | Prometheus: `http://prometheus.npon-observability.svc.cluster.local:9090`<br>Loki: `http://loki.npon-observability.svc.cluster.local:3100`<br>ClickHouse Native: `clickhouse.npon-data.svc.cluster.local:9000` (`np_on_db`) |
| `npon-observability/promtail` | Loki Push | `http://loki.npon-observability.svc.cluster.local:3100/loki/api/v1/push` |

### 4.3 Optional Zero-Trust `NetworkPolicy` Matrix

- **`npon-data`**: Allow ingress ONLY from `npon-apps` (DB ports `5432, 8123, 9000, 9042, 3306, 27017`) and `npon-observability` (`clickhouse:9000` from Grafana; `clickhouse:9363`, `scylla:9180` from Prometheus). Deny all other namespaces.
- **`npon-messaging`**: Allow ingress ONLY from `npon-apps` (`6379, 5672, 9092`) and `npon-observability` (`15692, 9644` from Prometheus).
- **`npon-apps`**: Allow external ingress ONLY to `sso-controller` (`14023, 15023`); allow intra-namespace gRPC (`40000, 40003, 40004`); allow Prometheus scrapes from `npon-observability`.
- **`npon-observability`**: Allow ingress to Grafana (`3000`) and Prometheus (`9090`, dev only); keep Loki (`3100`) and Alertmanager (`9093`) internal.

---

## 5. Public (`LoadBalancer`) vs Internal (`ClusterIP`) Exposure Matrix (Zero Port Collisions)

> **Collision Rule on Rancher Desktop k3s (`svclb`):** Every `LoadBalancer` port binds directly onto `0.0.0.0:<port>` on the Windows host (`PID 5860`). It **MUST NOT** collide with Traefik (`80, 443`), another k3s LB service, or any running Docker container (`PID 89292`) during side-by-side migration!

| Service | Target Namespace | Prod Exposure | Local-Dev Exposure (Side-by-Side w/ Docker) | Local-Dev Exposure (Post-Docker Retirement) | Container Port | Notes / Collision Guard |
|---|---|---|---|---|---|---|
| **Traefik** | `kube-system` | `LoadBalancer` `80, 443` | `LoadBalancer` `80, 443` | `LoadBalancer` `80, 443` | `80, 443` | Reserved by k3s — **never** expose Rancher/Nginx LB on `80/443` |
| **SSO Controller** | `npon-apps` | `LoadBalancer` `14023, 15023` | `LoadBalancer` `14023, 15023` | `LoadBalancer` `14023, 15023` | `14023` (HTTP), `15023` (gRPC) | **Public Entry Point** (delete old `npon-v2/sso-controller` LB first!) |
| **AccountService** | `npon-apps` | `ClusterIP` `40004, 40104` | `ClusterIP` `40004, 40104` | `ClusterIP` `40004, 40104` | `40004` (gRPC), `40104` (`/metrics`) | Internal S2S only (zero direct public exposure) |
| **GeneralService** | `npon-apps` | `ClusterIP` `40000, 40100` | `ClusterIP` `40000, 40100` | `ClusterIP` `40000, 40100` | `40000` (gRPC), `40100` (`/metrics`) | Internal S2S only |
| **TrackerService** | `npon-apps` | `ClusterIP` `40003, 40013` | `ClusterIP` `40003, 40013` | `ClusterIP` `40003, 40013` | `40003` (gRPC), `40013` (`/metrics`) | Internal S2S + Prometheus scrape |
| **Grafana** | `npon-observability` | `LoadBalancer` `3000` (or Ingress) | `LoadBalancer` `3000` | `LoadBalancer` `3000` | `3000` | Avoid `:3001` while Docker `grafana_dashboard` runs; delete old `npon-v2/grafana` LB first |
| **Prometheus** | `npon-observability` | `ClusterIP` `9090` | `LoadBalancer` `9090` | `LoadBalancer` `9090` | `9090` | Delete old `npon-v2/prometheus` LB first; `ClusterIP` in prod (`facare` rule) |
| **Alertmanager** | `npon-observability` | `ClusterIP` `9093` | `ClusterIP` `9093` (or `NodePort 30903`) | `ClusterIP` `9093` (or `NodePort 30903`) | `9093` | Never collides with Docker |
| **Loki / Promtail** | `npon-observability` | `ClusterIP` `3100` / `9080, 1514` | `ClusterIP` | `ClusterIP` | `3100` / `9080, 1514` | Internal only |
| **Redpanda Console** | `npon-messaging` | `ClusterIP` `8080` | `LoadBalancer` `8001->8080` | `LoadBalancer` `8001->8080` | `8080` | Delete old `npon-v2/redpanda-console` LB first |
| **PostgreSQL** | `npon-data` | `ClusterIP` `5432` | `ClusterIP` `5432` (use `port-forward 15432:5432`) | Optional `LoadBalancer` `5432` (dev DB tools) | `5432` | **Do NOT bind LB `:5432` while Docker `postgres_db` holds `:5432`!** |
| **ClickHouse** | `npon-data` | `ClusterIP` `8123, 9000, 9363` | `ClusterIP` | `ClusterIP` (optional LB `8123/9000` after Docker stops) | `8123, 9000, 9363` | Docker `clickhouse_db` holds `8123, 9000` until retired |
| **ScyllaDB** | `npon-data` | `ClusterIP` `9042, 9180` (+ headless) | `ClusterIP` | Optional `LoadBalancer` `9042` after Docker stops | `9042, 9180` | Docker `scylla-node1..3` hold `9042..9044` until retired |
| **MySQL** | `npon-data` | `ClusterIP` `3306` | `ClusterIP` | Optional `LoadBalancer` `3306` after Docker stops | `3306` | Docker `mysql_db` holds `3306` until retired |
| **MongoDB** | `npon-data` | `ClusterIP` `27017` | `ClusterIP` | Optional `LoadBalancer` `27017` after Docker stops | `27017` | Docker `mongodb_db` holds `27017` until retired |
| **Dragonfly** | `npon-messaging` | `ClusterIP` `6379` | `ClusterIP` | Optional `LoadBalancer` `6379` after Docker stops | `6379` | Docker `dragonfly_main` holds `6379` until retired |
| **RabbitMQ** | `npon-messaging` | `ClusterIP` `5672, 15672, 15692` | `ClusterIP` | Optional `LoadBalancer` `5672`, UI `15672` after Docker stops | `5672, 15672, 15692` | Docker `rabbitmq_broker` holds `5672, 15672` until retired |
| **Redpanda Kafka** | `npon-messaging` | `ClusterIP` `9092, 19092, 9644` | `ClusterIP` | `ClusterIP` | `9092, 19092, 9644` | Internal broker |
| **DB Admin UIs** (`pgadmin`, `phpmyadmin`, `mongo-express`, `dragonfly-ui`) | `npon-data` / `npon-messaging` | **Disabled / ClusterIP** | `ClusterIP` (`kubectl port-forward`) | `ClusterIP` (`kubectl port-forward`) | `80, 8081` | Zero host port waste; on-demand `port-forward` |

---

## 6. Zero-Loss Data Migration Plan (k3s `npon-v2` + Docker -> Multi-Namespace k3s)

> **Golden Rule:** Perform ALL backups to a timestamped local staging directory `D:\LeDucPr\migration_backup_20261211\` BEFORE deleting any `npon-v2` resource or stopping any Docker container. Because `npon-data`, `npon-messaging`, `npon-observability`, and `npon-apps` are brand-new namespaces, you can stand up all target StatefulSets side-by-side, restore + verify 100% row counts, cut over LB ports, and ONLY THEN scale down `npon-v2` and Docker containers.

### Phase 0: Pre-Flight & Staging Directory
```powershell
$BACKUP_DIR = "D:\LeDucPr\migration_backup_$(Get-Date -Format 'yyyyMMdd_HHmm')"
New-Item -ItemType Directory -Force -Path $BACKUP_DIR | Out-Null
```
1. Deploy namespaces (`00-namespaces/`) and StatefulSets in `npon-data` and `npon-messaging` with **`ClusterIP` services only** (zero port collisions with `npon-v2` or Docker!).
2. Wait until `postgres-0`, `clickhouse-0`, `mysql-0`, `mongodb-0`, `scylla-0` (in `npon-data`) and `dragonfly-0`, `rabbitmq-0`, `redpanda-0` (in `npon-messaging`) are `1/1 Ready`.

### Phase 1: PostgreSQL Migration (`npon-v2/postgres-0` + Docker `postgres_db` -> `npon-data/postgres-0`)

**Source of Truth Split (CRITICAL):**
- **`account` & `general`**: Dump from **k3s `npon-v2/postgres-0`** (newer, 2026-12-07!).
- **`meme`, `radenblazor`, `saga_verify`** (+ optional `account.saga_m3_reconcile_live`): Dump from **Docker `postgres_db`**.

```powershell
# 1A. Freeze writes briefly on npon-v2 apps before final dump (or take online consistent pg_dump -Fc)
kubectl -n npon-v2 scale deploy sso-controller account-service general-service --replicas=0

# 1B. Dump authoritative account & general from k3s npon-v2/postgres-0
kubectl -n npon-v2 exec postgres-0 -- pg_dump -U postgres -Fc account > "$BACKUP_DIR\k3s_account.dump"
kubectl -n npon-v2 exec postgres-0 -- pg_dump -U postgres -Fc general > "$BACKUP_DIR\k3s_general.dump"

# 1C. Dump Docker-only databases from Docker postgres_db (plus archive Docker account/general as safety backup)
docker exec postgres_db pg_dump -U postgres -Fc meme > "$BACKUP_DIR\docker_meme.dump"
docker exec postgres_db pg_dump -U postgres -Fc radenblazor > "$BACKUP_DIR\docker_radenblazor.dump"
docker exec postgres_db pg_dump -U postgres -Fc saga_verify > "$BACKUP_DIR\docker_saga_verify.dump"
docker exec postgres_db pg_dump -U postgres -Fc -t public.saga_m3_reconcile_live account > "$BACKUP_DIR\docker_account_saga_m3.dump"
docker exec postgres_db pg_dump -U postgres -Fc account > "$BACKUP_DIR\ARCHIVE_docker_account_older.dump"
docker exec postgres_db pg_dump -U postgres -Fc general > "$BACKUP_DIR\ARCHIVE_docker_general_older.dump"

# 1D. Create target databases in npon-data/postgres-0 and restore
foreach ($db in @("account","general","np_on_db","meme","radenblazor","saga_verify")) {
  kubectl -n npon-data exec postgres-0 -- psql -U postgres -d postgres -c "CREATE DATABASE $db;"
}
Get-Content "$BACKUP_DIR\k3s_account.dump" -Raw -Encoding Byte | kubectl -n npon-data exec -i postgres-0 -- pg_restore -U postgres -d account --no-owner --role=postgres
Get-Content "$BACKUP_DIR\k3s_general.dump" -Raw -Encoding Byte | kubectl -n npon-data exec -i postgres-0 -- pg_restore -U postgres -d general --no-owner --role=postgres
Get-Content "$BACKUP_DIR\docker_meme.dump" -Raw -Encoding Byte | kubectl -n npon-data exec -i postgres-0 -- pg_restore -U postgres -d meme --no-owner --role=postgres
Get-Content "$BACKUP_DIR\docker_radenblazor.dump" -Raw -Encoding Byte | kubectl -n npon-data exec -i postgres-0 -- pg_restore -U postgres -d radenblazor --no-owner --role=postgres
Get-Content "$BACKUP_DIR\docker_saga_verify.dump" -Raw -Encoding Byte | kubectl -n npon-data exec -i postgres-0 -- pg_restore -U postgres -d saga_verify --no-owner --role=postgres
Get-Content "$BACKUP_DIR\docker_account_saga_m3.dump" -Raw -Encoding Byte | kubectl -n npon-data exec -i postgres-0 -- pg_restore -U postgres -d account --no-owner --role=postgres
# Refresh planner stats immediately
foreach ($db in @("account","general","meme","radenblazor","saga_verify")) {
  kubectl -n npon-data exec postgres-0 -- psql -U postgres -d $db -c "ANALYZE;"
}
```
*(Note: On PowerShell 5.1, use `cmd /c "kubectl -n npon-data exec -i postgres-0 -- pg_restore -U postgres -d account --no-owner < $BACKUP_DIR\k3s_account.dump"` to avoid binary pipe mangling!)*

### Phase 2: ClickHouse Migration (`npon-v2/clickhouse-0` + Docker `clickhouse_db` -> `npon-data/clickhouse-0`)

**Source of Truth:** `npon-v2/clickhouse-0` (`np_on_db.system_log` = **23,122** rows; `mv_system_log_1m_stats` auto-repopulates when rows are inserted into `system_log`!). Also carry over Docker `saga_m3_reconcile_live` (**11** rows) if desired.

```powershell
# 2A. Freeze tracker-service writes briefly for clean snapshot
kubectl -n npon-v2 scale deploy tracker-service --replicas=0

# 2B. Export deduplicated Native format from k3s npon-v2/clickhouse-0
cmd /c "kubectl -n npon-v2 exec clickhouse-0 -- clickhouse-client -q `"SELECT * FROM np_on_db.system_log FINAL FORMAT Native`" > $BACKUP_DIR\k3s_system_log.native"

# 2C. Export Docker-only saga_m3_reconcile_live schema + data
docker exec clickhouse_db clickhouse-client -q "SHOW CREATE TABLE np_on_db.saga_m3_reconcile_live FORMAT TabSeparatedRaw" > "$BACKUP_DIR\docker_ch_saga_m3_ddl.sql"
cmd /c "docker exec clickhouse_db clickhouse-client -q `"SELECT * FROM np_on_db.saga_m3_reconcile_live FINAL FORMAT Native`" > $BACKUP_DIR\docker_ch_saga_m3.native"

# 2D. Restore into npon-data/clickhouse-0 (01-init-tables.sql already created system_log + mv_system_log_1m_stats!)
cmd /c "kubectl -n npon-data exec -i clickhouse-0 -- clickhouse-client -q `"INSERT INTO np_on_db.system_log FORMAT Native`" < $BACKUP_DIR\k3s_system_log.native"
cmd /c "kubectl -n npon-data exec -i clickhouse-0 -- clickhouse-client -n < $BACKUP_DIR\docker_ch_saga_m3_ddl.sql"
cmd /c "kubectl -n npon-data exec -i clickhouse-0 -- clickhouse-client -q `"INSERT INTO np_on_db.saga_m3_reconcile_live FORMAT Native`" < $BACKUP_DIR\docker_ch_saga_m3.native"
kubectl -n npon-data exec clickhouse-0 -- clickhouse-client -q "OPTIMIZE TABLE np_on_db.system_log FINAL;"
```

### Phase 3: MySQL Migration (Docker `mysql_db` -> `npon-data/mysql-0`)
```powershell
$myPw = (docker exec mysql_db printenv MYSQL_ROOT_PASSWORD).Trim()
cmd /c "docker exec -e MYSQL_PWD=$myPw mysql_db mysqldump -uroot --single-transaction --routines --triggers --databases np_on_db > $BACKUP_DIR\docker_mysql_np_on_db.sql"

$kMyPw = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String((kubectl -n npon-data get secret mysql-secret -o jsonpath='{.data.MYSQL_ROOT_PASSWORD}')))
cmd /c "kubectl -n npon-data exec -i mysql-0 -- env MYSQL_PWD=$kMyPw mysql -uroot < $BACKUP_DIR\docker_mysql_np_on_db.sql"
```

### Phase 4: MongoDB Migration (Docker `mongodb_db` -> `npon-data/mongodb-0`)
```powershell
$mgP = (docker exec mongodb_db printenv MONGO_INITDB_ROOT_PASSWORD).Trim()
# Dump np_on_db excluding empty udal_mongo_stress_* collections
cmd /c "docker exec mongodb_db mongodump -u admin -p $mgP --authenticationDatabase admin --db np_on_db --excludeCollectionsWithPrefix=udal_mongo_stress_ --archive > $BACKUP_DIR\docker_mongo_np_on_db.archive"

$kMgP = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String((kubectl -n npon-data get secret mongodb-secret -o jsonpath='{.data.MONGO_INITDB_ROOT_PASSWORD}')))
cmd /c "kubectl -n npon-data exec -i mongodb-0 -- mongorestore -u admin -p $kMgP --authenticationDatabase admin --archive < $BACKUP_DIR\docker_mongo_np_on_db.archive"
```

### Phase 5: ScyllaDB Migration (Docker `scylla-node1..3` -> `npon-data/scylla-0`)
**Prerequisite — Fix WSL2 AIO Limit First:**
```powershell
# Raise fs.aio-max-nr in WSL2 / Rancher Desktop VM (needed for both Docker Scylla recovery & k3s Scylla pods!)
wsl -d rancher-desktop -u root -- sysctl -w fs.aio-max-nr=1048576
# Also for Docker Desktop WSL distro if separate:
wsl -d docker-desktop -u root -- sysctl -w fs.aio-max-nr=1048576
docker restart scylla-node2 scylla-node3
# Verify all 3 nodes are UN:
docker exec scylla-node1 nodetool status
```
**Export Schema & Tables from Docker Scylla -> Restore to `npon-data/scylla-0`:**
```powershell
# 5A. Export schema and adapt RF for single-node local k3s (SimpleStrategy RF=1) OR keep NTS for 3-node prod
docker exec scylla-node1 cqlsh -e "DESCRIBE KEYSPACE scarlight;" > "$BACKUP_DIR\docker_scylla_scarlight_schema.cql"
# Note: For single-node k3s dev, replace NetworkTopologyStrategy with:
#   CREATE KEYSPACE IF NOT EXISTS scarlight WITH replication = {'class': 'SimpleStrategy', 'replication_factor': 1};

# 5B. Export every non-empty table via cqlsh COPY TO (using CONSISTENCY LOCAL_ONE)
foreach ($tbl in @("acc_srv_account","acc_srv_account_address","acc_srv_account_group","acc_srv_account_group_permission_controller","acc_srv_account_info","acc_srv_account_login","acc_srv_account_login_hist","acc_srv_account_mapping","acc_srv_account_menu","acc_srv_account_permission_controller","acc_srv_account_permission_exception","test_all_types")) {
  docker exec scylla-node1 cqlsh -e "CONSISTENCY LOCAL_ONE; COPY scarlight.$tbl TO '/tmp/$tbl.csv' WITH HEADER=true;"
  docker cp "scylla-node1:/tmp/$tbl.csv" "$BACKUP_DIR\scylla_$tbl.csv"
}

# 5C. Apply schema & COPY FROM into npon-data/scylla-0
kubectl -n npon-data cp "$BACKUP_DIR\docker_scylla_scarlight_schema.cql" scylla-0:/tmp/schema.cql
kubectl -n npon-data exec scylla-0 -- cqlsh -f /tmp/schema.cql
foreach ($tbl in @("acc_srv_account","acc_srv_account_address","acc_srv_account_group","acc_srv_account_group_permission_controller","acc_srv_account_info","acc_srv_account_login","acc_srv_account_login_hist","acc_srv_account_mapping","acc_srv_account_menu","acc_srv_account_permission_controller","acc_srv_account_permission_exception","test_all_types")) {
  kubectl -n npon-data cp "$BACKUP_DIR\scylla_$tbl.csv" "scylla-0:/tmp/$tbl.csv"
  kubectl -n npon-data exec scylla-0 -- cqlsh -e "COPY scarlight.$tbl FROM '/tmp/$tbl.csv' WITH HEADER=true;"
}
```
*(In `01-npon-data/scylladb.yaml` for local single-node k3s, set `replicas: 1` and `--smp 1 --memory 750M --overprovisioned 1 --developer-mode 1` so it consumes minimal RAM and avoids 3-node AIO contention; scale to `replicas: 3` via prod overlay.)*

### Phase 6: Messaging & Cache (`Dragonfly`, `RabbitMQ`, `Redpanda`)
- **Dragonfly (`npon-messaging/dragonfly-0`)**: Ephemeral cache (only 1 auto-regenerated key `AccountPermissionService.CatalogVersion`). No dump needed — apps automatically repopulate.
- **RabbitMQ (`npon-messaging/rabbitmq-0`)**: 0 queued messages on both Docker and k3s. Starting `npon-apps/account-service` auto-declares `NpOn_V2.AccountService.AccountSaveLoginEvent` & `AccountSaveLogoutEvent` (+ `.dlq`) cleanly without dragging in 100+ stale `NpOn.SagaStress.*` test queues from Docker!
- **Redpanda (`npon-messaging/redpanda-0`)**: Run the `redpanda-init` Job to recreate SCRAM user `npon_admin` + the 4 topics (`NpOn_V2.AccountService`, `npon.logs.error`, `npon.logs.warning`, `npon.logs.normal`). Ensure `tracker-service` consumer group drains `npon-v2/redpanda-0` before scaling down `npon-v2/tracker-service` so 0 unconsumed log messages are left behind.

### Phase 7: Cutover & Retirement Checklist (Zero Port Collisions)
1. **Verify ALL row counts** in Phase 8 table below (100% match required before proceeding!).
2. Delete old `LoadBalancer` services in `npon-v2` (`sso-controller`, `grafana`, `prometheus`, `redpanda-console`) to release host ports `14023, 15023, 3000, 9090, 8001`.
3. Deploy `03-npon-observability/` and `04-npon-apps/` (they bind `14023, 15023, 3000, 9090, 8001` cleanly).
4. Smoke test:
   - `sso-controller` login + permission query (`http://localhost:14023/...`) -> verifies `npon-apps` -> `npon-data/postgres` + `npon-messaging/dragonfly` + `rabbitmq` + `tracker-service` -> `redpanda` -> `clickhouse`.
   - Grafana (`http://localhost:3000`): verify Prometheus, Loki, ClickHouse datasources green + Trace Explorer returns live `system_log FINAL` + Loki returns `npon-apps` pod logs.
   - Prometheus (`http://localhost:9090/targets`): verify all targets `UP` and Alertmanager `1/1 Running` (0 restarts).
5. Stop standalone Docker DB containers (`docker stop postgres_db clickhouse_db mysql_db mongodb_db scylla-node1 scylla-node2 scylla-node3 dragonfly_main rabbitmq_broker grafana_dashboard pgadmin4_container phpmyadmin_ui mongo_express_ui dragonfly_ui`). **Keep Docker volumes for 7 days** as cold rollback backup before `docker volume prune`.
6. Delete legacy namespaces: `kubectl delete ns nponv2` (empty 277d orphan) and, after 24–48h soak test, `kubectl delete ns npon-v2`.

### Phase 8: Pre/Post Row-Count Verification Checklist (ZERO Data Loss Gate)

| Target StatefulSet (`ns`) | Database / Keyspace | Table / Collection | Authoritative Source | Expected Pre-Count | Post-Count Check Command |
|---|---|---|---|---:|---|
| `postgres-0` (`npon-data`) | `account` | `acc_srv_account` | k3s `npon-v2` | **20,689** | `psql -U postgres -d account -Atc "SELECT count(*) FROM acc_srv_account;"` |
| `postgres-0` (`npon-data`) | `account` | `acc_srv_account_address` | k3s `npon-v2` | **23,533** | `SELECT count(*) FROM acc_srv_account_address;` |
| `postgres-0` (`npon-data`) | `account` | `acc_srv_account_group` | k3s `npon-v2` | **3,213** | `SELECT count(*) FROM acc_srv_account_group;` |
| `postgres-0` (`npon-data`) | `account` | `acc_srv_account_info` | k3s `npon-v2` | **24,998** | `SELECT count(*) FROM acc_srv_account_info;` |
| `postgres-0` (`npon-data`) | `account` | `acc_srv_account_login` | k3s `npon-v2` | **176,636** | `SELECT count(*) FROM acc_srv_account_login;` |
| `postgres-0` (`npon-data`) | `account` | `acc_srv_account_mapping` | k3s `npon-v2` | **15,186** | `SELECT count(*) FROM acc_srv_account_mapping;` |
| `postgres-0` (`npon-data`) | `account` | `acc_srv_account_group_permission_controller` / `menu` / `perm` / `exc` | k3s `npon-v2` | **79 / 40 / 4 / 1** | `SELECT count(*) ...` per table |
| `postgres-0` (`npon-data`) | `account` | `saga_entity_audit` / `saga_outbox` / `saga_m3_reconcile_live` | k3s + Docker | **2 / 2 / 10** | `SELECT count(*) ...` per table |
| `postgres-0` (`npon-data`) | `general` | `fld_query_master` / `tblmaster` / `generic_formula` / `formula_config` | k3s `npon-v2` | **360 / 133 / 13 / 4** | `SELECT count(*) ...` per table |
| `postgres-0` (`npon-data`) | `meme` | `youtube_videos` | Docker `postgres_db` | **9,789** | `psql -U postgres -d meme -Atc "SELECT count(*) FROM youtube_videos;"` |
| `postgres-0` (`npon-data`) | `radenblazor` | All 14 tables total | Docker `postgres_db` | **27** | `query_to_xml` count sum across all 14 tables |
| `postgres-0` (`npon-data`) | `saga_verify` | All 13 tables total | Docker `postgres_db` | **19** | `SELECT count(*) ...` sum |
| `clickhouse-0` (`npon-data`) | `np_on_db` | `system_log` (`FINAL`) | k3s `npon-v2` | **>= 23,122** | `clickhouse-client -q "SELECT count() FROM np_on_db.system_log FINAL"` |
| `clickhouse-0` (`npon-data`) | `np_on_db` | `saga_m3_reconcile_live` | Docker `clickhouse_db` | **11** | `clickhouse-client -q "SELECT count() FROM np_on_db.saga_m3_reconcile_live FINAL"` |
| `mysql-0` (`npon-data`) | `np_on_db` | All 10 tables total | Docker `mysql_db` | **49** | `mysql -uroot -e "SELECT sum(table_rows) ..."` + exact `COUNT(*)` per table |
| `mongodb-0` (`npon-data`) | `np_on_db` | 8 non-empty collections total | Docker `mongodb_db` | **32** | `mongosh np_on_db --eval "db.getCollectionNames().reduce((s,c)=>s+db.getCollection(c).countDocuments(),0)"` |
| `scylla-0` (`npon-data`) | `scarlight` | `acc_srv_account` / `acc_srv_account_address` | Docker `scylla-node1` | **~9,393 / ~9,382** *(exact CSV line count - 1)* | Compare `wc -l scylla_<table>.csv` vs `cqlsh -e "SELECT count(*) FROM scarlight.<table>;"` |

---

## 7. Exact Observability, ClickHouse `FINAL`, & Saga TraceId Upgrades for `NpOn.Net-V2/Kubernetes/`

Concrete manifest upgrades derived from `facare-aiot-backend` + live k3s diagnostics:

### 7.1 Fix Alertmanager `CrashLoopBackOff` (`03-npon-observability/alertmanager.yaml`)
- Create a **dedicated `ConfigMap/alertmanager-config`** in `npon-observability` containing `alertmanager.yml` (never piggyback on `monitoring-prometheus-config`!).
- Mount with `mountPath: /etc/alertmanager/config.yml`, `subPath: alertmanager.yml`.
- Add `readinessProbe` (`GET /-/ready` on `:9093`) and `livenessProbe` (`GET /-/healthy` on `:9093`).

### 7.2 Upgrade ClickHouse (`01-npon-data/clickhouse.yaml`)
- Pin image to `clickhouse/clickhouse-server:24.8-alpine` (matching `facare`).
- **Delete redundant `clickhouse-grafana` Deployment/Service/PVC** (Grafana lives centrally in `npon-observability`).
- Add `ConfigMap/clickhouse-init-sql` mounted to `/docker-entrypoint-initdb.d/01-init-tables.sql` (auto-creates `np_on_db`, `system_log`, and `mv_system_log_1m_stats` with exact columns `bucket_minute`, `total_count`, `error_count`, `warning_count`, `total_duration_ms`).
- Add `ConfigMap/clickhouse-prometheus-config` mounted to `/etc/clickhouse-server/config.d/prometheus.xml` exposing `/metrics` on port **`9363`**, and add port `9363` to `Service/clickhouse`.

### 7.3 Upgrade RabbitMQ (`02-npon-messaging/rabbitmq.yaml`)
- Add `ConfigMap/rabbitmq-config` mounting `enabled_plugins` (`[rabbitmq_management,rabbitmq_prometheus].`) to `/etc/rabbitmq/enabled_plugins`.
- Add `Service/rabbitmq-metrics` (`ClusterIP`, port `15692`) with `prometheus.io/scrape: "true"`.

### 7.4 Upgrade Prometheus & Alert Rules (`03-npon-observability/prometheus.yaml`)
- Pin `prom/prometheus:v2.51.0` with `--storage.tsdb.retention.time=15d` (dev) / `30d` (prod) and `securityContext.runAsUser: 0`.
- Fix `tracker-service` scrape port from **`40003`** (gRPC) -> **`40013`** (`/metrics`) on `tracker-service.npon-apps.svc.cluster.local:40013`.
- Add full-fleet scrape jobs using cross-namespace FQDNs:
  - `npon-gateways`: `sso-controller.npon-apps.svc.cluster.local:14023` (once `/metrics` enabled on SSO)
  - `npon-microservices`: `account-service.npon-apps.svc.cluster.local:40104`, `general-service.npon-apps.svc.cluster.local:40100` (once dedicated HTTP/1.1 metrics port added like `facare`)
  - `npon-clickhouse`: `clickhouse.npon-data.svc.cluster.local:9363`
  - `npon-rabbitmq`: `rabbitmq-metrics.npon-messaging.svc.cluster.local:15692`
  - `npon-redpanda`: `redpanda.npon-messaging.svc.cluster.local:9644`
  - `npon-scylla`: `scylla.npon-data.svc.cluster.local:9180`
- Upgrade Alert Rules (`npon-tracker-alerts.yml`):
  - Change `npon_tracker_logs_dropped_total{severity_bucket="error"} > 0` -> **`increase(npon_tracker_logs_dropped_total{severity_bucket="error"}[5m]) > 0`** (prevents permanent firing after 1 historical drop!).
  - Add **`TrackerClickHouseDisabled`** (`npon_tracker_clickhouse_enabled == 0` for 2m) and **`NpOnServiceDown`** (`up{job=~"npon-.*|tracker-service"} == 0` for 1m).

### 7.5 Upgrade Loki & Promtail (`03-npon-observability/{loki,promtail}.yaml`)
- Increase Loki `retention_period`, `reject_old_samples_max_age`, and `max_look_back_period` from `24h` -> **`72h`** (dev) / **`168h`** (prod), and point `ruler.alertmanager_url` to `http://alertmanager.npon-observability.svc.cluster.local:9093`.
- Upgrade Promtail DaemonSet (`grafana/promtail:2.9.5`) with `tolerations: [{operator: Exists}]` and multi-namespace CRI pipeline:
  ```yaml
  scrape_configs:
    - job_name: npon-pods
      static_configs:
        - targets: [localhost]
          labels:
            job: npon-pods
            __path__: /var/log/pods/npon-*_*/*/*.log
      pipeline_stages:
        - cri: {}
        - regex:
            source: filename
            expression: '^/var/log/pods/(?P<namespace>npon-[^_]+)_(?P<pod>[^_]+)_[^/]+/(?P<container>[^/]+)/.*$'
        - labels:
            namespace:
            pod:
            container:
  ```

### 7.6 Upgrade Grafana with ClickHouse `FINAL` & Saga TraceId Explorer (`03-npon-observability/grafana.yaml`)
1. **Fix MV Column Bug:** Replace broken `minute_bucket` / `log_count` with actual schema columns **`bucket_minute`** / **`total_count`** in `np_on_db.mv_system_log_1m_stats` queries.
2. **Enforce ClickHouse `FINAL` on `ReplacingMergeTree` (`np_on_db.system_log`):**
   - Because `system_log` uses `ENGINE = ReplacingMergeTree(created_at)` and receives logs via at-least-once Kafka/RabbitMQ/Saga pipelines, **every** Grafana panel querying `np_on_db.system_log` MUST use **`FROM np_on_db.system_log FINAL`** with **`SETTINGS do_not_merge_across_partitions_select_final = 1`** (safe because `PARTITION BY (toYYYYMM(created_at), severity_bucket)` keeps each `id` within one partition, giving exact deduplication with minimal memory/CPU overhead!).
3. **Adopt `facare` Dual-Dashboard Provisioning + Default Home:**
   - Set `GF_DASHBOARDS_DEFAULT_HOME_DASHBOARD_PATH=/var/lib/grafana/dashboards/npon-trace-explorer-dashboard.json`.
   - **Dashboard 1 (`npon-trace-explorer` — NpOn Trace, Saga & Log Explorer):**
     - Template variables: `trace_id` (textbox: W3C TraceId / CorrelationId / SagaId), `account_id` (textbox), `search` (textbox), `service_name` (ClickHouse query `SELECT DISTINCT service_name FROM np_on_db.system_log FINAL WHERE service_name != '' ORDER BY service_name`), `severity_level` (`ERROR:3, WARN:2, INFO:1`), `severity_bucket` (`error,warning,normal` for Prometheus).
     - **Saga & Distributed Trace Timeline Panel** (auto-switches `ORDER BY` to `ASC` when `trace_id` is entered so HTTP Gateway -> gRPC -> Kafka/RabbitMQ -> Saga Outbox/Inbox -> DB hops read chronologically, and `DESC` when browsing live traffic):
       ```sql
       SELECT
           created_at AS time,
           multiIf(severity_bucket = 3, 'ERROR', severity_bucket = 2, 'WARN', 'INFO') AS level,
           multiIf(
               startsWith(action_name, 'Saga') OR positionCaseInsensitive(source, 'Saga') > 0, 'Saga',
               startsWith(action_name, 'RMQ '), 'RabbitMQ',
               startsWith(action_name, 'Kafka '), 'Kafka',
               log_type = 1, 'HTTP', log_type = 2, 'gRPC', log_type = 3, 'DB', log_type = 4, 'Audit', 'AppLog'
           ) AS channel,
           if(service_name = '', '(unknown)', service_name) AS service,
           if(correlation_id != '', correlation_id, trace_id) AS request_id,
           trace_id,
           action_name AS action,
           query_code,
           round(duration_ms, 1) AS duration_ms,
           error_code,
           error_message,
           message,
           account_id,
           client_ip
       FROM np_on_db.system_log FINAL
       WHERE $__timeFilter(created_at)
         AND (trimBoth(${trace_id:singlequote}) = ''
              OR trace_id = trimBoth(${trace_id:singlequote})
              OR correlation_id = trimBoth(${trace_id:singlequote})
              OR positionCaseInsensitive(trace_id, trimBoth(${trace_id:singlequote})) > 0
              OR positionCaseInsensitive(correlation_id, trimBoth(${trace_id:singlequote})) > 0)
       ORDER BY if(trimBoth(${trace_id:singlequote}) != '', toUnixTimestamp64Milli(toDateTime64(created_at, 3)), -toUnixTimestamp64Milli(toDateTime64(created_at, 3))) ASC
       LIMIT 200
       SETTINGS do_not_merge_across_partitions_select_final = 1
       ```
     - **Clickable Data Links** on `request_id` and `trace_id`:
       - Link 1: `/d/npon-trace-explorer?var-trace_id=${__value.raw}&${__url_time_range}` (Trace/Saga Timeline)
       - Link 2: `/d/npon-pod-logs?var-search=${__value.raw}&${__url_time_range}` (Loki stdout/stacktrace)
     - **Additional `facare`-proven panels (all with `FINAL`):** Top 20 Slowest Actions (`quantile(0.95)(duration_ms)`), Slow Requests `>= 2000ms`, Per-Service Error & Latency Summary, `mv_system_log_1m_stats` (using `bucket_minute` & `total_count`), Physical ZSTD Compression Ratio (`system.parts`), plus existing Prometheus 3-Partition Pipeline stats.
   - **Dashboard 2 (`npon-pod-logs` — NpOn Pod & Infrastructure Logs via Loki):**
     - Multi-namespace filter (`namespace` = `npon-apps | npon-data | npon-messaging | npon-observability`), `container` dropdown, `search` textbox (TraceId/SagaId/text), and top navigation back-link to `/d/npon-trace-explorer?var-trace_id=${search}`.

---

## 8. Thuật Ngữ Song Ngữ (Bilingual Glossary)

| Thuật ngữ Tiếng Anh | Dịch Tiếng Việt | Mô tả Tiếng Việt |
|---|---|---|
| Multi-Namespace Isolation | Cô lập đa phân vùng không gian tên | Tách riêng hạ tầng CSDL (`npon-data`), hàng đợi (`npon-messaging`), giám sát (`npon-observability`) và dịch vụ ứng dụng (`npon-apps`) trong Kubernetes. |
| FQDN Cross-Namespace DNS | Tên miền nội bộ đầy đủ liên phân vùng | Định dạng `<service>.<namespace>.svc.cluster.local` để các Pod ở các namespace khác nhau gọi nhau ổn định. |
| ReplacingMergeTree + `FINAL` | Bảng hợp nhất chống trùng + truy vấn `FINAL` | Cơ chế ClickHouse tự khử bản ghi trùng theo phiên bản `created_at` ngay tại thời điểm truy vấn thay vì chờ tiến trình gộp nền. |
| Service LoadBalancer (`svclb`) | Cân bằng tải dịch vụ k3s | DaemonSet mặc định của Rancher k3s ánh xạ cổng dịch vụ `LoadBalancer` trực tiếp ra cổng mạng máy chủ. |
| CRI Log Pipeline | Đường ống phân tách log chuẩn CRI | Bộ phân tích của Promtail tách định dạng log Container Runtime Interface và trích xuất nhãn `namespace`, `pod`, `container`. |
| Cutover & Soak Test | Chuyển mạch & kiểm thử ngâm tải | Quy trình chuyển lưu lượng sang cụm mới sau khi đối khớp 100% số bản ghi và giữ dữ liệu cũ dự phòng trước khi giải phóng. |
