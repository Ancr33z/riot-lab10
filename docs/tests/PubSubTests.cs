using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using CarService.Server;
using Xunit;
using Xunit.Abstractions;

namespace CarService.Tests;

public class PubSubTests
{
    readonly ITestOutputHelper output;
    public PubSubTests(ITestOutputHelper output) => this.output=output;
    static RepairEvent Event(string type="RepairCreated",int id=1,long revision=1) => new(Guid.NewGuid(),type,id,DateTimeOffset.UtcNow,"Client1",revision,new() {Id=id,Description="Test"});
    static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value,new JsonSerializerOptions(JsonSerializerDefaults.Web));
    void Log(string text) => output.WriteLine($"[{DateTimeOffset.UtcNow:O}] {text}");
    static void Subscribe(Broker broker,Subscriber subscriber,params string[] types)
    { broker.Register(subscriber); foreach(string type in types) broker.Subscribe(subscriber.Name,type); }

    [Theory]
    [InlineData("CreateRepairOrder","RepairCreated")]
    [InlineData("AssignMechanic","MechanicAssigned")]
    [InlineData("CloseRepair","RepairCompleted")]
    public void EventContainsTypeEntityTimeClientAndSnapshot(string operation,string expectedType)
    {
        var order=new RepairOrder {Id=5,Description="Original"};
        var message=Assert.Single(Publisher.CreateEvents(operation,order,7,"Client2"));
        message.Validate(); order.Description="Changed";
        Assert.Equal(expectedType,message.EventType); Assert.Equal(5,message.EntityId);
        Assert.Equal("Client2",message.ClientId); Assert.Equal(7,message.Revision);
        Assert.NotEqual(default,message.Timestamp); Assert.Equal("Original",message.Data.Description);
    }

    [Fact]
    public async Task Routing_OnlySubscribedTypesAreDelivered()
    {
        var broker=new Broker("B1"); var logger=new LoggerSubscriber(); var mechanic=new MechanicSubscriber();
        Subscribe(broker,logger,"RepairCreated"); Subscribe(broker,mechanic,"MechanicAssigned");
        var publisher=new Publisher(broker);
        Assert.True(publisher.Publish(Event(),Log).Accepted);
        Assert.True(publisher.Publish(Event("MechanicAssigned"),Log).Accepted);
        await broker.WaitForIdleAsync();
        Assert.Equal("RepairCreated",Assert.Single(logger.Events).EventType);
        Assert.Equal("MechanicAssigned",Assert.Single(mechanic.Orders).Value.EventType);
    }

    [Fact]
    public async Task ThreeSubscribers_ReceiveOneEvent_AndNotificationSkipsAssignment()
    {
        var system=new PubSubSystem(output:Log);
        Assert.Equal(3,system.Publisher.Publish(Event(),Log).Recipients);
        await system.First.WaitForIdleAsync();
        Assert.All(Json(system.Status()).GetProperty("subscribers").EnumerateArray(),s=>Assert.Equal(1,s.GetProperty("processedCount").GetInt32()));
        Assert.Equal(2,system.Publisher.Publish(Event("MechanicAssigned"),Log).Recipients);
        await system.First.WaitForIdleAsync();
        Assert.Single(Json(system.Status()).GetProperty("notifications").EnumerateArray());
    }

    [Fact]
    public async Task IndependentSubscribers_SlowOneDoesNotBlockPublicationOrFastOne()
    {
        var broker=new Broker("B1"); var slow=new MechanicSubscriber(1000); var fast=new LoggerSubscriber();
        Subscribe(broker,slow,"RepairCreated"); Subscribe(broker,fast,"RepairCreated");
        var fastDone=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void LogEvent(string line) { Log(line); if(line.Contains("Subscriber Logger END")) fastDone.TrySetResult(); }
        var timer=Stopwatch.StartNew();
        new Publisher(broker).Publish(Event(),LogEvent);
        await fastDone.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0,slow.ProcessedCount);
        await broker.WaitForIdleAsync();
        Assert.Equal(1,slow.ProcessedCount); Assert.True(timer.ElapsedMilliseconds>=950);
    }

    [Fact]
    public async Task SubscriberUnavailable_StaysQueued_AndOthersContinue()
    {
        var broker=new Broker("B1"); var logger=new LoggerSubscriber(); var broken=new MechanicSubscriber {Available=false};
        Subscribe(broker,logger,"RepairCreated"); Subscribe(broker,broken,"RepairCreated");
        new Publisher(broker).Publish(Event(),Log); await broker.WaitForIdleAsync();
        Assert.Equal(1,logger.ProcessedCount); Assert.Equal(0,broken.ProcessedCount);
        Assert.Single(Json(broker.Status()).GetProperty("pending").EnumerateArray());
        broken.Available=true; await broker.RetryAsync();
        Assert.Equal(1,broken.ProcessedCount); Assert.Equal(1,logger.ProcessedCount);
        Assert.Empty(Json(broker.Status()).GetProperty("pending").EnumerateArray());
    }

    [Fact]
    public async Task Retry_AttemptOneFails_AttemptTwoFails_AttemptThreeSucceeds()
    {
        var broker=new Broker("B1"); var flaky=new FlakySubscriber();
        Subscribe(broker,flaky,"RepairCreated");
        new Publisher(broker).Publish(Event(),Log); await broker.WaitForIdleAsync();
        Assert.Equal(0,flaky.ProcessedCount);
        await broker.RetryAsync(); Assert.Equal(0,flaky.ProcessedCount);
        await broker.RetryAsync(); Assert.Equal(1,flaky.ProcessedCount);
        Assert.Equal(3,flaky.Attempts);
        Assert.Empty(Json(broker.Status()).GetProperty("pending").EnumerateArray());
    }

    [Fact]
    public async Task BrokerFailure_UsesSecondBroker_AndBothDownReturnsPublicationError()
    {
        var one=new Broker("B1") {Available=false}; var two=new Broker("B2"); var logger=new LoggerSubscriber();
        Subscribe(one,logger,"RepairCreated"); Subscribe(two,logger,"RepairCreated");
        var publisher=new Publisher(one,two);
        Assert.Equal("B2",publisher.Publish(Event(),Log).Broker);
        await two.WaitForIdleAsync(); Assert.Equal(1,logger.ProcessedCount);
        two.Available=false;
        var failed=publisher.Publish(Event(),Log);
        Assert.False(failed.Accepted); Assert.Contains("недоступны",failed.Error);
    }

    [Fact]
    public async Task OfflineBroker_RetainsPendingEventsUntilItReturns()
    {
        var broker=new Broker("B1"); var logger=new LoggerSubscriber {Available=false};
        Subscribe(broker,logger,"RepairCreated"); broker.Publish(Event(),Log); await broker.WaitForIdleAsync();
        broker.Available=false; logger.Available=true; await broker.RetryAsync();
        Assert.Single(Json(broker.Status()).GetProperty("pending").EnumerateArray());
        broker.Available=true; await broker.RetryAsync();
        Assert.Equal(1,logger.ProcessedCount); Assert.Empty(Json(broker.Status()).GetProperty("pending").EnumerateArray());
    }

    [Fact]
    public async Task NewAnalyticsSubscriber_DoesNotRequireChangingPublisher()
    {
        var system=new PubSubSystem(output:Log); var publisher=system.Publisher;
        publisher.Publish(Event(),Log); await system.First.WaitForIdleAsync();
        await system.ControlAsync("AddAnalytics",new());
        Assert.Same(publisher,system.Publisher);
        publisher.Publish(Event(),Log); await system.First.WaitForIdleAsync();
        Assert.Equal(1,Json(system.Status()).GetProperty("analytics").GetProperty("RepairCreated").GetInt32());
        await Assert.ThrowsAsync<ArgumentException>(()=>system.ControlAsync("AddAnalytics",new()));
    }

    [Fact]
    public async Task DuplicateEventAcrossBrokers_IsProcessedOnce()
    {
        var one=new Broker("B1"); var two=new Broker("B2"); var analytics=new AnalyticsSubscriber();
        Subscribe(one,analytics,"RepairCreated"); Subscribe(two,analytics,"RepairCreated");
        var message=Event(); one.Publish(message,Log); two.Publish(message,Log);
        await Task.WhenAll(one.WaitForIdleAsync(),two.WaitForIdleAsync());
        Assert.Equal(1,analytics.ProcessedCount); Assert.Equal(1,analytics.Counts["RepairCreated"]);
    }

    [Fact]
    public async Task LateOlderEvent_DoesNotOverwriteNewerMechanicView()
    {
        var subscriber=new MechanicSubscriber();
        await subscriber.HandleAsync(Event("MechanicAssigned",revision:2),Log,default);
        await subscriber.HandleAsync(Event("RepairCreated",revision:2),Log,default);
        await subscriber.HandleAsync(Event("RepairCompleted",revision:1),Log,default);
        Assert.Equal("MechanicAssigned",subscriber.Orders[1].EventType);
    }

    [Fact]
    public void InvalidEventUnregisteredSubscriberAndUnknownType_AreReported()
    {
        var broker=new Broker("B1"); var publisher=new Publisher(broker);
        Assert.False(publisher.Publish(Event("Unknown"),Log).Accepted);
        Assert.False(publisher.Publish(Event() with {Id=Guid.Empty},Log).Accepted);
        Assert.Throws<ArgumentException>(()=>broker.Subscribe("missing","RepairCreated"));
        broker.Register(new LoggerSubscriber());
        Assert.Throws<ArgumentException>(()=>broker.Subscribe("Logger","Unknown"));
        var noRecipients=publisher.Publish(Event(),Log);
        Assert.True(noRecipients.Accepted); Assert.Equal(0,noRecipients.Recipients);
    }

    [Fact]
    public async Task TcpTwoClients_CreateEvents_AndRollbackCreatesNone()
    {
        string folder=Path.Combine(Path.GetTempPath(),"riot-pubsub-"+Guid.NewGuid());
        using var stop=new CancellationTokenSource();
        var storage=new ReplicatedStorage(Path.Combine(folder,"primary.db"),Path.Combine(folder,"replica.db"));
        var events=new PubSubSystem(output:Log,lifetime:stop.Token); var logs=new ConcurrentQueue<string>();
        var server=new CarService.Server.Server(new RequestHandler(storage,events),0,logs.Enqueue);
        var running=server.RunAsync(stop.Token);
        string Request(string op,object data)=>JsonSerializer.Serialize(new {operation=op,data});
        object Order(int customer)=>new {customerId=customer,carId=customer,serviceId=1,description="Network event"};
        try
        {
            var responses=await Task.WhenAll(
                CarService.Client.Client.SendAsync(Request("CreateRepairOrder",Order(1)),server.Port),
                CarService.Client.Client.SendAsync(Request("CreateRepairOrder",Order(2)),server.Port));
            foreach(string response in responses) { using var json=JsonDocument.Parse(response); Assert.True(json.RootElement.GetProperty("success").GetBoolean()); Assert.True(json.RootElement.GetProperty("publications")[0].GetProperty("accepted").GetBoolean()); }
            await events.First.WaitForIdleAsync();
            Assert.Equal(6,Json(events.First.Status()).GetProperty("delivered").GetInt32());
            var rollback=new Input { CustomerId=1,CarId=1,ServiceId=1,Description="Rollback",MechanicId=1,AssignedFrom=DateTimeOffset.UtcNow,AssignedUntil=DateTimeOffset.UtcNow.AddDays(1),Fault="after-create" };
            using var failed=JsonDocument.Parse(await CarService.Client.Client.SendAsync(Request("CreateAndAssign",rollback),server.Port));
            Assert.False(failed.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal(6,Json(events.First.Status()).GetProperty("delivered").GetInt32());
            Assert.Contains(logs,line=>line.Contains("Publisher PUBLISH")&&line.Contains("Client=Client1"));
            Assert.Contains(logs,line=>line.Contains("Publisher PUBLISH")&&line.Contains("Client=Client2"));
        }
        finally { stop.Cancel(); await running; await Task.WhenAll(events.First.WaitForIdleAsync(),events.Second.WaitForIdleAsync()); foreach(var line in logs) Log(line); foreach(string file in Directory.GetFiles(folder)) File.Delete(file); Directory.Delete(folder); }
    }

    sealed class FlakySubscriber : Subscriber
    {
        public int Attempts {get;private set;}
        public FlakySubscriber():base("Flaky") {}
        protected override void Process(RepairEvent message) { if(++Attempts<3) throw new IOException("Temporary delivery failure"); }
    }
}
