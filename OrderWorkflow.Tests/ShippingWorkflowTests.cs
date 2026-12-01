using System.Reflection;
using Dapr.Workflow;
using Diagrid.Labs.Catalyst.OrderWorkflow.OrderManager;
using Diagrid.Labs.Catalyst.OrderWorkflow.OrderManager.Model;
using NSubstitute;

namespace OrderWorkflow.Tests;

public class ShippingWorkflowTests
{
    [Fact]
    public async Task AlternatesTimersAndNotificationsThroughTheShippingStages()
    {
        var context = Substitute.For<WorkflowContext>();

        await new ShippingWorkflow().RunAsync(context, new ShippingWorkflowInput { OrderId = "order-1" });

        var calls = context.ReceivedCalls()
            .Select(c => c.GetMethodInfo().Name switch
            {
                nameof(WorkflowContext.CreateTimer) => "timer:" + ((TimeSpan)c.GetArguments()[0]!).TotalSeconds,
                nameof(WorkflowContext.CallActivityAsync) => "notify:" + ((NotificationRequest)c.GetArguments()[1]!).Status,
                _ => null,
            })
            .Where(x => x is not null)
            .ToList();

        Assert.Equal(
            ["timer:10", "notify:label_created", "timer:5", "notify:picked_up", "timer:5", "notify:out_for_delivery", "timer:5", "notify:delivered"],
            calls);
    }
}
