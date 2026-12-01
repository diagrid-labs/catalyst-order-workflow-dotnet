using Aspire.Hosting.Eventing;
using Aspire.Hosting.Lifecycle;

namespace Diagrid.Labs.Catalyst.OrderWorkflow.Development.AppHost;

// note: Each Dapr sidecar is a separate resource, so the service's WaitFor(cache) doesn't apply to it.
// Without this, daprd can start before Valkey accepts connections (for example while its image is
// being pulled), fail to load the state component and exit.
// see: https://gist.github.com/davidfowl/86a7c0fd3e419f5714d0c03c8c1bca3c
class FlowDaprSidecarAnnotations : IDistributedApplicationEventingSubscriber
{
    private static readonly string[] SidecarNames =
    [
        "order-manager-dapr-cli",
        "inventory-service-dapr-cli",
        "notification-service-dapr-cli",
    ];

    public Task SubscribeAsync(
        IDistributedApplicationEventing eventing,
        DistributedApplicationExecutionContext executionContext,
        CancellationToken cancellationToken)
    {
        eventing.Subscribe<BeforeStartEvent>((@event, _) =>
        {
            var resourceMap = @event.Model.Resources.ToDictionary(r => r.Name, r => r);

            foreach (var sidecarName in SidecarNames)
            {
                resourceMap[sidecarName].Annotations.Add(new WaitAnnotation(resourceMap["cache"], WaitType.WaitUntilHealthy));
            }

            return Task.CompletedTask;
        });

        return Task.CompletedTask;
    }
}
