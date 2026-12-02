using System.Collections.Concurrent;
using System.Text.Json;
using CarService.Server;
using Xunit;
using Xunit.Abstractions;

namespace CarService.Tests;

public class ReplicationTests
{
    readonly ITestOutputHelper output;
    public ReplicationTests(ITestOutputHelper output) => this.output = output;
    static Input Order() => new() { CustomerId = 1, CarId = 1, ServiceId = 1, Description = "Test" };
    static Input Assignment(int id = 1) => new() { RepairOrderId = id, MechanicId = 1,
        AssignedFrom = DateTimeOffset.UtcNow.AddMinutes(-1), AssignedUntil = DateTimeOffset.UtcNow.AddDays(1) };

    [Fact]
    public void InitialCopies_AreIndependentAndEqual()
    {
        using var app = new Copies();
        Assert.NotEqual(app.Primary.PathName, app.Replica.PathName);
        Assert.True(File.Exists(app.Primary.PathName)); Assert.True(File.Exists(app.Replica.PathName));
        Assert.Equal(app.Primary.Snapshot(), app.Replica.Snapshot());
    }

    [Fact]
    public async Task ThreeSequentialChanges_AreReplicatedIncludingMechanic()
    {
        using var app = new Copies();
        foreach (var (operation, data) in new[] { ("CreateRepairOrder",Order()), ("AssignMechanic",Assignment()), ("CloseRepair",new Input { RepairOrderId = 1 }) })
        {
            var result = await app.Storage.ExecuteAsync(operation, data, output.WriteLine);
            Assert.Equal("Primary", result.Storage); Assert.Equal("SUCCESS", result.Replication);
            Assert.Equal(app.Primary.Snapshot(), app.Replica.Snapshot());
        }
        Assert.Equal(3, app.Primary.Revision());
    }

    [Fact]
    public async Task Failover_ReadWriteRecovery_UsesLatestReplicaAndReturnsToPrimary()
    {
        using var app = new Copies();
        await app.Storage.ExecuteAsync("CreateRepairOrder", Order());
        await app.Set("Primary", false);
        Assert.Equal("Replica", (await app.Storage.ExecuteAsync("GetState",new())).Storage);
        Assert.Equal("Replica", (await app.Storage.ExecuteAsync("AssignMechanic", Assignment())).Storage);
        await app.Set("Primary", true);
        Assert.NotEqual(app.Primary.Snapshot(), app.Replica.Snapshot());
        var status = await app.Storage.ExecuteAsync("StorageStatus", new()); output.WriteLine(JsonSerializer.Serialize(status));
        await app.Storage.ExecuteAsync("SynchronizeStorage", new(), output.WriteLine);
        Assert.Equal(app.Primary.Snapshot(), app.Replica.Snapshot());
        Assert.Equal("Primary", (await app.Storage.ExecuteAsync("CloseRepair",new() { RepairOrderId = 1 })).Storage);
        Assert.Equal(app.Primary.Snapshot(), app.Replica.Snapshot());
    }

    [Fact]
    public async Task BothUnavailable_ReturnError_AndServerStateCanBeRecovered()
    {
        using var app = new Copies();
        await app.Set("Primary",false); await app.Set("Replica",false);
        await Assert.ThrowsAsync<IOException>(() => app.Storage.ExecuteAsync("GetState", new()));
        await app.Set("Replica",true);
        Assert.Equal("Replica", (await app.Storage.ExecuteAsync("CreateRepairOrder",Order())).Storage);
    }

    [Fact]
    public async Task ReplicaUnavailable_WriteWarns_AndStaleFailoverIsRejected()
    {
        using var app = new Copies();
        await app.Set("Replica",false);
        var written = await app.Storage.ExecuteAsync("CreateRepairOrder",Order(),output.WriteLine);
        Assert.Equal("SKIPPED",written.Replication); Assert.NotNull(written.Warning);
        await app.Set("Replica",true); await app.Set("Primary",false);
        var error = await Assert.ThrowsAsync<IOException>(() => app.Storage.ExecuteAsync("GetState",new()));
        Assert.Contains("устарела",error.Message);
        await app.Set("Primary",true);
        await app.Storage.ExecuteAsync("SynchronizeStorage",new());
        Assert.Equal(app.Primary.Snapshot(),app.Replica.Snapshot());
    }

    [Fact]
    public async Task Restart_DoesNotOverwriteNewerReplica()
    {
        using var app = new Copies();
        await app.Set("Primary",false);
        await app.Storage.ExecuteAsync("CreateRepairOrder",Order());
        var restarted = new ReplicatedStorage(app.Primary.PathName,app.Replica.PathName);
        var result = await restarted.ExecuteAsync("GetState",new());
        Assert.Equal("Replica",result.Storage); Assert.Single((RepairOrder[])result.Data);
        await restarted.ExecuteAsync("SynchronizeStorage",new());
        Assert.Equal(app.Primary.Snapshot(),app.Replica.Snapshot());
    }

    [Fact]
    public async Task PartialChangeWithoutTransaction_IsAlsoReplicated()
    {
        using var app = new Copies();
        var input = Assignment(); input.CustomerId=1; input.CarId=1; input.ServiceId=1; input.Description="Partial";
        input.UseTransaction=false; input.Fault="after-create";
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.Storage.ExecuteAsync("CreateAndAssign",input));
        Assert.Equal(app.Primary.Snapshot(),app.Replica.Snapshot());
        using var c = app.Replica.Open(); Assert.Null(Assert.Single(Database.ReadOrders(c)).MechanicId);
    }

    [Fact]
    public async Task RolledBackOperation_DoesNotChangeEitherCopy()
    {
        using var app = new Copies();
        string before = app.Primary.Snapshot();
        var input = Assignment(); input.CustomerId=1; input.CarId=1; input.ServiceId=1; input.Description="Rollback";
        input.Fault="after-create";
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.Storage.ExecuteAsync("CreateAndAssign",input));
        Assert.Equal(before,app.Primary.Snapshot()); Assert.Equal(before,app.Replica.Snapshot());
    }

    [Fact]
    public async Task RealPrimaryConnectionFailure_UsesReplica()
    {
        using var app = new Copies();
        File.Move(app.Primary.PathName,app.Primary.PathName+".offline");
        Assert.Equal("Replica",(await app.Storage.ExecuteAsync("CreateRepairOrder",Order())).Storage);
        await Assert.ThrowsAsync<IOException>(() => app.Storage.ExecuteAsync("SynchronizeStorage",new()));
        File.Move(app.Primary.PathName+".offline",app.Primary.PathName);
        await app.Storage.ExecuteAsync("SynchronizeStorage",new());
        Assert.Equal(app.Primary.Snapshot(),app.Replica.Snapshot());
    }

    [Fact]
    public async Task BrokenReplica_ProducesWarningWithoutRepeatingCommittedOperation()
    {
        using var app = new Copies();
        File.Move(app.Replica.PathName,app.Replica.PathName+".offline");
        var result=await app.Storage.ExecuteAsync("CreateRepairOrder",Order());
        Assert.NotNull(result.Warning);
        using var c=app.Primary.Open(); Assert.Single(Database.ReadOrders(c));
    }

    [Fact]
    public void Unit_SameFileForBothCopies_IsRejectedBeforeOpeningDatabase()
    {
        Assert.Throws<ArgumentException>(()=>new ReplicatedStorage("same.db","same.db"));
    }

    [Fact]
    public async Task TcpClients_FailoverReadAndWrite_BothSucceed()
    {
        using var app = new Copies(); using var stop = new CancellationTokenSource();
        var logs = new ConcurrentQueue<string>();
        var server = new CarService.Server.Server(new RequestHandler(app.Storage),0,logs.Enqueue);
        var running=server.RunAsync(stop.Token);
        string Request(string op, object data)=>JsonSerializer.Serialize(new { operation=op,data });
        try
        {
            await app.Set("Primary",false);
            var results=await Task.WhenAll(
                CarService.Client.Client.SendAsync(Request("GetState",new {}),server.Port),
                CarService.Client.Client.SendAsync(Request("CreateRepairOrder",Order()),server.Port));
            foreach(var text in results) { using var json=JsonDocument.Parse(text); Assert.True(json.RootElement.GetProperty("success").GetBoolean()); Assert.Equal("Replica",json.RootElement.GetProperty("storage").GetString()); }
            using var bad=JsonDocument.Parse(await CarService.Client.Client.SendAsync("invalid",server.Port));
            Assert.False(bad.RootElement.GetProperty("success").GetBoolean());
        }
        finally { stop.Cancel(); await running; foreach(var line in logs) output.WriteLine(line); }
    }

    [Theory]
    [InlineData("none",true,1)]
    [InlineData("after-create",false,0)]
    [InlineData("commit",false,0)]
    public async Task TransactionRegression_BothCopiesReflectCommitOrRollback(string fault,bool success,int count)
    {
        using var app=new Copies();
        var input=Assignment(); input.CustomerId=1; input.CarId=1; input.ServiceId=1; input.Description="Transaction"; input.Fault=fault;
        var handler=new RequestHandler(app.Storage);
        using var json=JsonDocument.Parse(await handler.HandleAsync(JsonSerializer.Serialize(new {operation="CreateAndAssign",data=input})));
        Assert.Equal(success,json.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal(app.Primary.Snapshot(),app.Replica.Snapshot());
        using var c=app.Primary.Open(); Assert.Equal(count,Database.ReadOrders(c).Length);
    }

    [Fact]
    public async Task ConcurrentMechanicAssignments_OneSucceedsAndBothCopiesAgree()
    {
        using var app=new Copies();
        await app.Storage.ExecuteAsync("CreateRepairOrder",Order());
        await app.Storage.ExecuteAsync("CreateRepairOrder",Order());
        var handler=new RequestHandler(app.Storage);
        Task<string> Assign(int id)=>Task.Run(()=>handler.HandleAsync(JsonSerializer.Serialize(new {operation="AssignMechanic",data=Assignment(id)})));
        var results=await Task.WhenAll(Assign(1),Assign(2));
        int successes=0;
        foreach(var result in results) { using var json=JsonDocument.Parse(result); if(json.RootElement.GetProperty("success").GetBoolean()) successes++; }
        Assert.Equal(1,successes); Assert.Equal(app.Primary.Snapshot(),app.Replica.Snapshot());
    }

    sealed class Copies : IDisposable
    {
        readonly string folder=Path.Combine(Path.GetTempPath(),"riot-lab5-"+Guid.NewGuid());
        public Database Primary { get; }
        public Database Replica { get; }
        public ReplicatedStorage Storage { get; }
        public Copies() { Primary=new(Path.Combine(folder,"primary.db")); Replica=new(Path.Combine(folder,"replica.db")); Storage=new(Primary.PathName,Replica.PathName); }
        public Task<StorageResult> Set(string name,bool available)=>Storage.ExecuteAsync("SetStorageAvailable",new() {Storage=name,Available=available});
        public void Dispose() { foreach(string file in Directory.GetFiles(folder)) File.Delete(file); Directory.Delete(folder); }
    }
}
