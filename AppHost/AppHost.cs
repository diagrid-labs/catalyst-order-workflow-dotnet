using Diagrid.Labs.Catalyst.OrderWorkflow.Development.AppHost;

var builder = DistributedApplication.CreateBuilder(args);

var useCatalyst = Environment.GetEnvironmentVariable("USE_CATALYST") switch { "1" or "true" => true, _ => false, };

// note: These are the three core services that make up this solution.
var orderManager = builder.AddDotnetProject("order-manager", "../OrderManager/OrderManager.csproj");
var inventoryService = builder.AddDotnetProject("inventory-service", "../InventoryService/InventoryService.csproj");
var notificationService = builder.AddDotnetProject("notification-service", "../NotificationService/NotificationService.csproj");


//
// note: This extension method further configures the services to run against Diagrid
if (useCatalyst) builder.ConfigureForCatalyst(orderManager, inventoryService, notificationService);
//
// note: This extension method further configures the services to run locally with Dapr sidecar processes
else builder.ConfigureForLocal(orderManager, inventoryService, notificationService);

builder.Build().Run();
