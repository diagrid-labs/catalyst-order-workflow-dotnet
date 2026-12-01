using System.Reflection;
using Dapr.Workflow;
using Diagrid.Labs.Catalyst.OrderWorkflow.Common.Domain;
using Diagrid.Labs.Catalyst.OrderWorkflow.OrderManager;
using Diagrid.Labs.Catalyst.OrderWorkflow.OrderManager.Model;
using NSubstitute;
using InventoryItem = Diagrid.Labs.Catalyst.OrderWorkflow.OrderManager.Model.InventoryItem;

namespace OrderWorkflow.Tests;

// The workflow has no compensation step: every failure path tells the customer with a "failed"
// notification, then either ends normally (handled) or rethrows (payment outage -> FAILED).
public class OrderProcessingWorkflowTests
{
    private static OrderPayload Order(string customerId = "customer-1") => new()
    {
        OrderId = "order-1",
        CustomerId = customerId,
        Items = [new OrderItem("sku-1", 2, 10m)],
        TotalAmount = 20m,
    };

    private static Task<OrderResult> Run(WorkflowContext context, OrderPayload? order = null) =>
        new OrderProcessingWorkflow().RunAsync(context, order ?? Order());

    private static WorkflowContext Context(
        ValidationResult? validation = null,
        PaymentResult? payment = null,
        Exception? paymentException = null,
        InventorySearchResult? inventory = null,
        InventoryUpdateResult? reserve = null)
    {
        var context = Substitute.For<WorkflowContext>();

        context.CallActivityAsync<ValidationResult>("ValidateOrderActivity", Arg.Any<object?>(), Arg.Any<WorkflowTaskOptions?>())
            .Returns(Task.FromResult(validation ?? new ValidationResult(true, "ok")));

        var pay = context.CallActivityAsync<PaymentResult>("ProcessPaymentActivity", Arg.Any<object?>(), Arg.Any<WorkflowTaskOptions?>());
        if (paymentException is not null)
            pay.Returns(Task.FromException<PaymentResult>(paymentException));
        else
            pay.Returns(Task.FromResult(payment ?? new PaymentResult(true, "ok")));

        context.CallActivityAsync<InventorySearchResult>("CheckInventoryActivity", Arg.Any<object?>(), Arg.Any<WorkflowTaskOptions?>())
            .Returns(Task.FromResult(inventory ?? new InventorySearchResult { Statuses = [new ItemStatus("sku-1", 5)] }));
        context.CallActivityAsync<InventoryUpdateResult>("UpdateInventoryActivity", Arg.Any<object?>(), Arg.Any<WorkflowTaskOptions?>())
            .Returns(Task.FromResult(reserve ?? new InventoryUpdateResult(true, "ok")));
        context.CallChildWorkflowAsync<ShippingWorkflowOutput>("ShippingWorkflow", Arg.Any<object?>(), Arg.Any<ChildWorkflowTaskOptions?>())
            .Returns(Task.FromResult(new ShippingWorkflowOutput()));
        context.CallActivityAsync<int>("CustomerFeedbackDelay", Arg.Any<object?>(), Arg.Any<WorkflowTaskOptions?>())
            .Returns(Task.FromResult(45));

        return context;
    }

    private static List<(string Name, object? Input)> Activities(WorkflowContext context) =>
        context.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(WorkflowContext.CallActivityAsync))
            .Select(c => ((string)c.GetArguments()[0]!, c.GetArguments()[1]))
            .ToList();

    private static List<string> Statuses(WorkflowContext context) =>
        Activities(context)
            .Where(a => a.Name == "SendNotificationActivity")
            .Select(a => ((NotificationRequest)a.Input!).Status)
            .ToList();

    private static List<string> Stages(WorkflowContext context) =>
        context.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(WorkflowContext.SetCustomStatus))
            .Select(c => ((OrderProgress)c.GetArguments()[0]!).Stage)
            .ToList();

    [Fact]
    public async Task CallsTheActivitiesInOrderOnTheHappyPath()
    {
        var context = Context();

        var result = await Run(context);

        Assert.Equal(new OrderResult(true, "Order order-1 processed successfully"), result);
        var names = Activities(context).Select(a => a.Name).ToList();
        Assert.Equal("SendNotificationActivity", names[0]);
        Assert.Equal("ValidateOrderActivity", names[1]);
        Assert.Equal("ProcessPaymentActivity", names[2]);
        // The payment notification and the campaign start are scheduled together, in this order.
        Assert.Equal(["SendNotificationActivity", "StartCampaignActivity"], names.Skip(3).Take(2));
        Assert.Equal(
            ["CheckInventoryActivity", "UpdateInventoryActivity", "SendNotificationActivity", "CustomerFeedbackDelay", "SendNotificationActivity"],
            names.Skip(5));
        Assert.Equal(["created", "payment_processed", "shipped", "feedback"], Statuses(context));
    }

    [Fact]
    public async Task RunsTheShippingWorkflowAsAChildAndWaitsOutTheFeedbackDelay()
    {
        var context = Context();

        await Run(context);

        await context.Received(1).CallChildWorkflowAsync<ShippingWorkflowOutput>(
            "ShippingWorkflow",
            Arg.Is<object?>(o => ((ShippingWorkflowInput)o!).OrderId == "order-1"),
            Arg.Any<ChildWorkflowTaskOptions?>());
        await context.Received(1).CreateTimer(TimeSpan.FromSeconds(45), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PublishesCustomStatusStagesAlongTheHappyPath()
    {
        var context = Context();

        await Run(context);

        Assert.Equal(
            ["created", "validating", "processing_payment", "payment_processed", "checking_inventory",
             "reserving_inventory", "shipping", "awaiting_feedback", "completed"],
            Stages(context));
    }

    [Fact]
    public async Task PassesTheOrderDetailsToTheActivities()
    {
        var context = Context();

        await Run(context);

        var activities = Activities(context);
        var validation = (OrderValidationRequest)activities.Single(a => a.Name == "ValidateOrderActivity").Input!;
        Assert.Equal("order-1", validation.OrderId);
        Assert.Equal("customer-1", validation.CustomerId);
        Assert.Equal([new OrderItem("sku-1", 2, 10m)], validation.Items);
        Assert.Equal(new PaymentRequest("order-1", "customer-1", 20m), activities.Single(a => a.Name == "ProcessPaymentActivity").Input);
        var inventory = (InventoryCheckRequest)activities.Single(a => a.Name == "CheckInventoryActivity").Input!;
        Assert.Equal([new InventoryItem("sku-1", 2)], inventory.Items);
        var reserve = (InventoryUpdateRequest)activities.Single(a => a.Name == "UpdateInventoryActivity").Input!;
        Assert.Equal("reserve", reserve.Operation);
    }

    [Fact]
    public async Task StopsAfterAFailedNotificationWhenValidationFails()
    {
        var context = Context(validation: new ValidationResult(false, "Customer ID is required"));

        var result = await Run(context, Order(customerId: ""));

        Assert.Equal(new OrderResult(false, "Order validation failed: Customer ID is required"), result);
        Assert.Equal(
            ["SendNotificationActivity", "ValidateOrderActivity", "SendNotificationActivity"],
            Activities(context).Select(a => a.Name));
        Assert.Equal(["created", "failed"], Statuses(context));
        Assert.Equal("validation_failed", Stages(context)[^1]);
    }

    [Fact]
    public async Task StopsAfterAFailedNotificationWhenThePaymentIsDeclined()
    {
        var context = Context(payment: new PaymentResult(false, "Payment amount exceeds limit"));

        var result = await Run(context);

        Assert.Equal(new OrderResult(false, "Payment processing failed: Payment amount exceeds limit"), result);
        Assert.DoesNotContain(Activities(context), a => a.Name is "CheckInventoryActivity" or "UpdateInventoryActivity");
        Assert.Equal(["created", "failed"], Statuses(context));
        Assert.Equal("payment_declined", Stages(context)[^1]);
    }

    [Fact]
    public async Task NotifiesThenRethrowsWhenPaymentRetriesAreExhausted()
    {
        var failure = new WorkflowTaskFailedException(
            "Task failed",
            new WorkflowTaskFailureDetails("System.InvalidOperationException", "Payment gateway unavailable (simulated outage)", null));
        var context = Context(paymentException: failure);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => Run(context, Order("fail-payment")));

        Assert.Equal("Order order-1 failed: Payment gateway unavailable (simulated outage)", thrown.Message);
        Assert.Same(failure, thrown.InnerException);
        Assert.Equal(["created", "failed"], Statuses(context));
        Assert.DoesNotContain(Activities(context), a => a.Name is "CheckInventoryActivity" or "UpdateInventoryActivity");
        Assert.Equal("payment_failed", Stages(context)[^1]);
    }

    [Fact]
    public async Task GivesPaymentAShorterRetryPolicyThanTheOtherActivities()
    {
        var context = Context();

        await Run(context);

        WorkflowTaskOptions? OptionsFor(string activity) => context.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(WorkflowContext.CallActivityAsync) && (string)c.GetArguments()[0]! == activity)
            .Select(c => (WorkflowTaskOptions?)c.GetArguments()[2])
            .First();

        Assert.Equal(4, OptionsFor("ProcessPaymentActivity")!.RetryPolicy!.MaxNumberOfAttempts);
        Assert.Equal(8, OptionsFor("ValidateOrderActivity")!.RetryPolicy!.MaxNumberOfAttempts);
    }

    [Fact]
    public async Task StopsAfterAFailedNotificationWhenReservingInventoryFails()
    {
        var context = Context(reserve: new InventoryUpdateResult(false, "Insufficient stock"));

        var result = await Run(context);

        Assert.Equal(new OrderResult(false, "Inventory update failed: Insufficient stock"), result);
        Assert.Equal(["created", "payment_processed", "failed"], Statuses(context));
        await context.DidNotReceive().CallChildWorkflowAsync<ShippingWorkflowOutput>(
            Arg.Any<string>(), Arg.Any<object?>(), Arg.Any<ChildWorkflowTaskOptions?>());
        Assert.Equal("inventory_failed", Stages(context)[^1]);
    }

    [Fact]
    public async Task NotifiesAboutOutOfStockItemsButStillReservesAndShips()
    {
        var outOfStock = new InventorySearchResult { Statuses = [new ItemStatus("sku-1", 0)] };
        var context = Context(inventory: outOfStock);

        var result = await Run(context);

        Assert.True(result.Success);
        Assert.Equal(["created", "payment_processed", "failed", "shipped", "feedback"], Statuses(context));
        Assert.Contains(Activities(context), a => a.Name == "UpdateInventoryActivity");
    }
}
