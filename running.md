## Prerequisites

- A compatible [Docker](https://www.docker.com/products/docker-desktop) or [Podman](https://podman.io) installation
- [.NET 10 SDK](https://dotnet.microsoft.com/download). `global.json` pins 10.0.400 or a later patch.
- [Dapr CLI](https://docs.dapr.io/getting-started/install-dapr-cli) 1.19, with Dapr runtime 1.19.2 initialized locally. Remove any older runtime first:

  ```bash
  dapr uninstall --all
  dapr init --runtime-version 1.19.2
  dapr --version
  ```

  `dapr --version` should report CLI 1.19.x and runtime 1.19.2.
- The [Aspire CLI](https://aspire.dev/get-started/install-cli/), pinned to 17.0.0 (an Aspire 13 CLI can't run this AppHost). Install it with:

  ```shell
  curl -sSL https://aka.ms/aspire/get/install.sh | bash -s -- --version 17.0.0
  ```

  On Windows, in PowerShell:

  ```powershell
  & ([scriptblock]::Create((irm https://aka.ms/aspire/get/install.ps1))) -Version 17.0.0
  ```

## Run with Aspire

![Running](/images/running.webp)

This solution runs via a dotnet Aspire AppHost.  Aspire takes care of launching your application and any of its dependencies under a single run profile.

Running Aspire projects is familiar and can be done via CLI or within your favourite IDE. The AppHost project is configured with two run profiles in `launchSettings.json`.
  - **Local** - `http-local` - Run everything on your workstation, using local Dapr instances for all Dapr functionality.
  - **Diagrid** - `http-local-catalyst` - Run the services locally on your workstation, connecting to Diagrid for all Dapr functionality.

1. Install the prerequisites above
2. Make sure Dapr is initialized with runtime 1.19.2 (see Prerequisites)
3. Run `docker rm dapr_redis dapr_zipkin --force` -- this cleans up some default containers we'll be replacing

Finally, you can start the project either via your IDE by selecting the `http-local` run profile, or via the CLI:

```bash
cd AppHost
dotnet run
```

### Local developer tools

When running locally, you can use these tools:

- Diagrid Dashboard for workflow visibility: [Diagrid Dashboard docs](https://docs.diagrid.io/develop/diagrid-dashboard)
- Scalar API tester: [http://localhost:8081/scalar](http://localhost:8081/scalar)

![Diagrid Dashboard](/images/diagrid-dashboard-workflow.png)

---

## Run with Aspire & Diagrid

An alternative run profile provided as this project allows you to run services locally while also connecting to
live Diagrid resources. This scenario communicates from your laptop to Diagrid services, instead of running
the Dapr sidecars locally.

Running with the Diagrid profile has the following prerequisites:

- [Diagrid CLI](https://docs.diagrid.io/references/diagrid/diagrid-cli-intro/)
- A diagrid Account, visit [catalyst.diagrid.io](https://catalyst.diagrid.io)
- [.NET SDK](https://dotnet.microsoft.com/en-us)

Before running the project, grab the values for your Diagrid project and apps, and run the following commands in
the `AppHost` project directory, substituting the values as appropriate:

```bash
cd AppHost
dotnet user-secrets set "OrderManagerCatalystApiToken" "YOUR_CATALYST_ORDER_MANAGER_API_TOKEN_HERE"
dotnet user-secrets set "OrderManagerCatalystGrpcEndpoint" "YOUR_CATALYST_ORDER_MANAGER_GRPC_ENDPOINT_HERE"
dotnet user-secrets set "OrderManagerCatalystHttpEndpoint" "YOUR_CATALYST_ORDER_MANAGER_HTTP_ENDPOINT_HERE"
dotnet user-secrets set "InventoryServiceCatalystApiToken" "YOUR_CATALYST_INVENTORY_SERVICE_API_TOKEN_HERE"
dotnet user-secrets set "InventoryServiceCatalystGrpcEndpoint" "YOUR_CATALYST_INVENTORY_SERVICE_GRPC_ENDPOINT_HERE"
dotnet user-secrets set "InventoryServiceCatalystHttpEndpoint" "YOUR_CATALYST_INVENTORY_SERVICE_HTTP_ENDPOINT_HERE"
```

Then, all you need to do is run the project with the `http-local-catalyst` profile either from the CLI or using your IDE.

```bash
cd AppHost
dotnet run --profile http-local-catalyst
```

---

## Run with the Dapr CLI

You can also run the services locally using the Dapr CLI.

1. Use the multi-app run file with the following command

```bash
dapr run -f dapr.yaml
```

2. Otherwise, run the services individually.

- Run the inventory service

```bash
dapr run --app-id inventory-service --app-port 8082 --dapr-http-port 6002 --resources-path ../components -- dotnet run --project InventoryService.csproj
```

- Run the order manager workflow:

```bash
dapr run --app-id order-manager --app-port 8081 --dapr-http-port 6003 --resources-path ../components -- dotnet run --project OrderManager.csproj
```

- Run the notification service with web UI:

```bash
dapr run --app-id notification-service --app-port 8083 --dapr-http-port 6004 --resources-path ../components -- dotnet run --project NotificationService.csproj
```

3. Open the Notification Dashboard in your browser at `http://localhost:8083` to see real-time notifications

4. Start a new order workflow using the VSCode Extension REST Client Extension using the [endpoints.http](./endpoints.http) file or curl commands

---

## Run on Diagrid with the Diagrid CLI

1. Login to your Diagrid account. Ensure you are logged into the correct organization and project.

```bash
diagrid login
```

2. Use the Diagrid CLI to launch the project on Diagrid

```bash
diagrid dev run --file dapr.yaml --project <your-project>
```

> **Do not point this at the shared `order-workflow` project.** That project backs the hosted
> demo at https://catalyst-demo.diagrid.us/. A dev session reuses its three existing App IDs
> and rewrites the shared `inventory-store` and `shop-activity` components, so while your
> session runs the public demo points at your laptop and is broken for everyone else. Create
> your own project first with `diagrid project create`, and check what a run would touch with
> `diagrid dev run --file dapr.yaml --project <your-project> --dry-run`.

3. Import the [subscription.yaml](components/catalyst/subscription.yaml) file into Diagrid subscriptions: https://catalyst.r1.diagrid.io/subscriptions.

4. Navigate to the Diagrid Console and kick off an order in the UI [http://localhost:8083/](http://localhost:8083/) to see the workflow running.

5. Run the following to stop the dev tunnels:

```bash
diagrid dev stop -f dapr.yaml
```

---

## Quick API smoke tests (local)

Use these after starting the app locally (Aspire or Dapr CLI).

Inventory is seeded automatically when `inventory-service` starts, so there is normally
nothing to initialize. To reseed it mid-session, call the inventory service directly on port
**8082** (this route is on `inventory-service`, not `order-manager`):

```bash
curl -X POST http://localhost:8082/inventory/initialize
```

1. Start an order workflow. The response includes the `orderId`:

```bash
curl -X POST http://localhost:8081/order \
  -H "Content-Type: application/json" \
  -d '{
    "orderId": null,
    "customerId": "Alice",
    "items": [
      {"productId": "prod-001", "quantity": 2, "price": 29.99},
      {"productId": "prod-002", "quantity": 1, "price": 49.99}
    ]
  }'
```

2. Check the order (replace `{orderId}`):

```bash
curl http://localhost:8081/order/{orderId}
```

3. Check inventory for a single product:

```bash
curl http://localhost:8081/inventory/prod-001
```

4. Search inventory via service invocation to `inventory-service`:

```bash
curl -X POST http://localhost:8081/inventory/search \
  -H "Content-Type: application/json" \
  -d '{
    "items": [
      {"productId": "prod-001", "quantity": 2},
      {"productId": "prod-002", "quantity": 1}
    ]
  }'
```

5. Open the Notification UI:

```text
http://localhost:8083/
```

For additional request examples, use [endpoints.http](./endpoints.http).
