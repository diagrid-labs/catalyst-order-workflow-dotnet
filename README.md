# Diagrid E-Commerce Demo

![Architecture Diagram](/images/Catalyst-Order-Workflow.png)

This demo application showcases workflows and local development with Dapr using an e-commerce scenario. The scenario consists of three microservices:

- **Order Management Service** (`order-manager`) - A controller app that orchestrates order processing
- **Inventory Service** (`inventory-service`) - A worker app that manages inventory and processes notifications
- **Notification Service** (`notification-service`) - A web app with a UI dashboard that displays real-time order notifications

Under its default configuration, the applications in this solution do not depend on any external services.

The project features these Dapr building blocks:

 - [Workflow](https://docs.dapr.io/developing-applications/building-blocks/workflow/workflow-overview)
 - [Pub/Sub](https://docs.dapr.io/developing-applications/building-blocks/pubsub/pubsub-overview)
 - [Service Invocation](https://docs.dapr.io/developing-applications/building-blocks/service-invocation/service-invocation-overview)
 - [State management](https://docs.dapr.io/developing-applications/building-blocks/state-management/state-management-overview)

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download). `global.json` pins 10.0.400 or a later patch.
- Docker (or Podman) and the [Dapr CLI](https://docs.dapr.io/getting-started/install-dapr-cli). Remove an older runtime and initialize 1.19.2:

  ```bash
  dapr uninstall --all
  dapr init --runtime-version 1.19.2
  dapr --version
  ```
- The [Aspire CLI](https://aspire.dev/get-started/install-cli/), pinned to 17.0.0 (an Aspire 13 CLI can't run this AppHost):

  ```shell
  curl -sSL https://aka.ms/aspire/get/install.sh | bash -s -- --version 17.0.0
  ```

  On Windows, in PowerShell:

  ```powershell
  & ([scriptblock]::Create((irm https://aka.ms/aspire/get/install.ps1))) -Version 17.0.0
  ```

The full run instructions are in [running.md](./running.md).

## Run, deploy, and release notes

- Local development: use [running.md](./running.md).
- External Kubernetes deployment: use [deploy.md](./deploy.md) (external/manual flow).
- Internal environments use Argo CD to sync this repository (see [Argo/demo-app.yaml](./Argo/demo-app.yaml)).
- Internal reliability testing also uses Chaos Mesh (see [chaos-mesh.md](./chaos-mesh.md)).
- Release updates: bump `.github/workflows/build-push-ecr.yml` (`IMAGE_VERSION`) and update image tags in:
  - `k8s/demo-services/order-manager.yaml`
  - `k8s/demo-services/inventory-service.yaml`
  - `k8s/demo-services/notification-service.yaml`

Argo CD access (internal):

To inspect internal Argo CD state:

```bash
kubectl -n argocd port-forward svc/argocd-server 8084:80
argocd admin initial-password -n argocd
```

Then open `http://localhost:8084` and sign in with user `admin` and the password from the command above.

## Technologies Used

- [Dapr](https://dapr.io/)
- [Diagrid](https://www.diagrid.io/catalyst)
- [.NET and Aspire](https://learn.microsoft.com/dotnet/aspire/get-started/aspire-overview)

## Required Environment Variables

These Dapr environment variables are required by the services:

- `APP_ID`
- `APP_PORT`
- `DAPR_API_TOKEN`
- `DAPR_HTTP_ENDPOINT`
- `DAPR_GRPC_ENDPOINT`

For local Aspire runs, these are set automatically. For Diagrid-backed runs/deployments, provide values from your Diagrid project and App IDs.

## Notification UI

The Notification Service provides a real-time web dashboard for viewing order notifications. Access it at `http://localhost:8083` when running the application.

Features:
- **Real-time Updates**: Notifications appear instantly using SignalR
- **Statistics Dashboard**: View counts of total notifications and orders
- **Notification History**: See all past notifications with metadata
- **Create Orders**: Submit new orders through the UI form

## Workflow flow diagram

![Workflow](/images/workflow.png)

### Workflow steps used in the demo

The `OrderProcessingWorkflow` runs this sequence:

1. Send `created` notification.
2. Validate the order.
3. Process payment.
  - If successful, send `payment_processed` notification and start the campaign activity. These two run concurrently.
4. Check inventory for requested items.
5. Reserve inventory.
6. Send `shipped` notification.
7. Run `ShippingWorkflow` as a child workflow (see below).
8. Wait a randomised 40-90 seconds, then send `feedback` notification.

A successful run therefore produces eight notifications and ends on `feedback`. There is no
`completed` notification.

### Custom status

Both workflows publish a custom status (`{"stage": ..., "detail": ...}`) with `SetCustomStatus` as they progress, so you can see where an order is without reading history. `OrderProcessingWorkflow` stages: `created`, `validating`, `processing_payment`, `payment_processed`, `checking_inventory`, `reserving_inventory`, `shipping`, `awaiting_feedback`, `completed`, plus `validation_failed`, `payment_declined`, `payment_failed` and `inventory_failed` on the failure paths. `ShippingWorkflow` stages: `label_pending`, `awaiting_pickup`, `in_transit`, `out_for_delivery`, `delivered`.

### Failure behavior

- Validation failure sends `failed` and ends workflow.
- Payment failure sends `failed` and ends workflow.
- Inventory update failure sends `failed` and ends workflow.

### Child workflow and delays

After `shipped`, the order workflow calls `ShippingWorkflow` as a **child workflow**. It walks
through the shipping stages using durable workflow timers:

| Notification | Delay before it |
|---|---|
| `label_created` | 10s |
| `picked_up` | 5s |
| `out_for_delivery` | 5s |
| `delivered` | 5s |

The child workflow takes about 25 seconds end to end. Once it returns, the parent waits a
randomised **40-90 seconds** (the `CustomerFeedbackDelay` activity picks the duration) before
sending `feedback` and completing.
### Failed workflow scenario

Create an order with customer ID `fail-payment` (in the UI form, or `endpoints.http`). The payment activity throws as if the gateway is down, Dapr retries it 4 times (1s, 2s, 4s backoff), then the workflow sends a `failed` notification and ends with runtime status `FAILED` (unlike the handled failures above, which complete normally). Inspect, pause or rerun it from the Catalyst workflow view.

### Shipping delay

The pauses are workflow timers, not thread sleeps - the workflow is checkpointed while it
waits, so it survives the host process restarting. A full run takes roughly two minutes.

## API and Test References

For endpoint and request examples, use:

- [order-manager.openapi.json](./order-manager.openapi.json)
- [endpoints.http](./endpoints.http)

For full run/deploy instructions, use:

- [running.md](./running.md)
- [deploy.md](./deploy.md)
