using System.Collections.Concurrent;
using System.Text.Json;
using CarService.Server;
using Xunit;
using Xunit.Abstractions;

namespace CarService.Tests;

public class ConsensusTests
{
    readonly ITestOutputHelper output;
    public ConsensusTests(ITestOutputHelper output)=>this.output=output;
    void Log(string line)=>output.WriteLine($"[{DateTimeOffset.UtcNow:O}] {line}");
    ConsensusCluster Cluster()=>new(Log,30);
    static JsonElement Json(object value)=>JsonSerializer.SerializeToElement(value,new JsonSerializerOptions(JsonSerializerDefaults.Web));
    static Task<StorageResult> Apply()=>Task.FromResult(new StorageResult(new RepairOrder {Id=1,Status="Completed"},"Test","NOT_REQUIRED"));
    static Task<object> Set(ConsensusCluster cluster,int id,bool available)=>cluster.ControlAsync("SetNodeAvailable",new() {NodeId=id,Available=available});

    [Fact]
    public async Task FiveNodes_HaveUniqueIdsPeersStatesAndExactlyOneHighestLeader()
    {
        var cluster=Cluster();
        Assert.Equal(new[] {1,2,3,4,5},cluster.Nodes.Select(x=>x.Id));
        Assert.All(cluster.Nodes,n=>Assert.Equal(4,Json(n.Snapshot()).GetProperty("peers").GetArrayLength()));
        await cluster.CheckAsync(true);
        Assert.Equal(5,Assert.Single(cluster.Nodes.Where(x=>x.Role=="LEADER")).Id);
        Assert.All(cluster.Nodes,n=>Assert.True(n.Available));
        Assert.All(cluster.Nodes,n=>Assert.Equal(5,Json(n.Snapshot()).GetProperty("knownLeader").GetInt32()));
    }

    [Theory]
    [InlineData(5,4)]
    [InlineData(4,3)]
    [InlineData(3,2)]
    [InlineData(2,2)]
    public void Majority_IsCalculatedFromFixedMembership(int total,int expected)=>Assert.Equal(expected,ConsensusCluster.MajorityFor(total));

    [Theory]
    [InlineData(0,true,5)]
    [InlineData(1,true,4)]
    [InlineData(2,true,3)]
    [InlineData(3,false,2)]
    [InlineData(5,false,0)]
    public async Task FailureExperiments_ApplyDecisionOnlyWithThreeVotes(int failed,bool achieved,int yes)
    {
        var cluster=Cluster();
        foreach(var node in cluster.Nodes.Where(x=>x.Id>5-failed)) node.Responding=false;
        bool applied=false;
        var result=await cluster.ProposeAsync(1,"Completed",()=> { applied=true; return Apply(); });
        Assert.Equal(achieved,result.Achieved); Assert.Equal(achieved,applied);
        Assert.Equal(3,result.Majority); Assert.Equal(yes,result.Yes);
        Assert.Equal(failed,result.NoResponse);
        if(achieved) Assert.All(cluster.Nodes.Where(x=>x.Available),n=>Assert.Equal("Completed",Json(n.Snapshot()).GetProperty("repairs").GetProperty("1").GetString()));
        else Assert.All(cluster.Nodes,n=>Assert.Empty(Json(n.Snapshot()).GetProperty("repairs").EnumerateObject()));
    }

    [Theory]
    [InlineData(2,true)]
    [InlineData(3,false)]
    public async Task NegativeVotes_AreCountedAndCanPreventConsensus(int negative,bool achieved)
    {
        var cluster=Cluster();
        for(int id=1;id<=negative;id++) await cluster.ControlAsync("SetNodeVote",new() {NodeId=id,Approve=false});
        bool applied=false;
        var result=await cluster.ProposeAsync(1,"Completed",()=> {applied=true;return Apply();});
        Assert.Equal(achieved,result.Achieved); Assert.Equal(negative,result.No);
        Assert.Equal(5-negative,result.Yes); Assert.Equal(achieved,applied);
    }

    [Fact]
    public async Task MissingHeartbeat_DetectsLeaderFailureAndElectsNodeFour()
    {
        var logs=new ConcurrentQueue<string>(); var cluster=new ConsensusCluster(logs.Enqueue,30);
        await cluster.CheckAsync(true); cluster.Nodes[4].Responding=false;
        await cluster.CheckAsync();
        Assert.False(cluster.Nodes[4].Available);
        Assert.Equal(4,Assert.Single(cluster.Nodes.Where(x=>x.Role=="LEADER")).Id);
        Assert.Contains(logs,line=>line.Contains("Node5 HEARTBEAT TIMEOUT"));
        Assert.Contains(logs,line=>line.Contains("NEW ELECTION START"));
        Assert.Contains(logs,line=>line.Contains("Node4 elected as LEADER"));
    }

    [Fact]
    public async Task RepeatedElection_StillHasOnlyOneLeader()
    {
        var cluster=Cluster();
        await Task.WhenAll(cluster.CheckAsync(true),cluster.CheckAsync(true),cluster.CheckAsync(true));
        Assert.Equal(5,Assert.Single(cluster.Nodes.Where(x=>x.Role=="LEADER")).Id);
    }

    [Fact]
    public async Task RecoveredNode_LearnsMissedDecisionBeforeLeadingAgain()
    {
        var cluster=Cluster(); await Set(cluster,5,false);
        Assert.True((await cluster.ProposeAsync(1,"Completed",Apply)).Achieved);
        Assert.Empty(Json(cluster.Nodes[4].Snapshot()).GetProperty("repairs").EnumerateObject());
        await Set(cluster,5,true);
        Assert.Equal(5,Assert.Single(cluster.Nodes.Where(x=>x.Role=="LEADER")).Id);
        Assert.Equal("Completed",Json(cluster.Nodes[4].Snapshot()).GetProperty("repairs").GetProperty("1").GetString());
        Assert.True((await cluster.ProposeAsync(1,"Completed",Apply)).Achieved);
    }

    [Fact]
    public async Task FailedDatabaseOperation_DoesNotChangeAgreedState()
    {
        var cluster=Cluster();
        await Assert.ThrowsAsync<IOException>(()=>cluster.ProposeAsync(1,"Completed",()=>throw new IOException("Database failure")));
        Assert.All(cluster.Nodes,n=>Assert.Empty(Json(n.Snapshot()).GetProperty("repairs").EnumerateObject()));
        var status=Json(await cluster.ControlAsync("ClusterStatus",new()));
        Assert.False(status.GetProperty("lastAttempt").GetProperty("achieved").GetBoolean());
        Assert.True((await cluster.ProposeAsync(1,"Completed",Apply)).Achieved);
    }

    [Fact]
    public async Task InvalidMessagesAndWrongSender_AreRejected()
    {
        var cluster=Cluster(); await cluster.CheckAsync(true); var node=cluster.Nodes[0];
        Assert.Equal("ERROR",(await node.ReceiveAsync(new(999,1,"HEARTBEAT"),default)).Result);
        Assert.Equal("ERROR",(await node.ReceiveAsync(new(5,1,"UNKNOWN"),default)).Result);
        Assert.Equal("ERROR",(await node.ReceiveAsync(new(2,1,"PROPOSE",1,1,"Completed"),default)).Result);
        Assert.Equal("ERROR",(await node.ReceiveAsync(new(5,1,"PROPOSE",1,1,"BadStatus"),default)).Result);
        Assert.Equal("ERROR",(await node.ReceiveAsync(new(5,1,"COMMIT",1,1,"Completed",Voters:new[] {1,1,1}),default)).Result);
        Assert.Empty(Json(node.Snapshot()).GetProperty("repairs").EnumerateObject());
        await Set(cluster,1,false);
        await Assert.ThrowsAsync<ArgumentException>(()=>cluster.ControlAsync("SetNodeVote",new() {NodeId=1}));
        await Assert.ThrowsAsync<ArgumentException>(()=>cluster.ControlAsync("SetNodeAvailable",new() {NodeId=99}));
    }

    [Fact]
    public async Task CommunicationError_ReturnsNoResponseInsteadOfCrashing()
    {
        var node=new ClusterNode(1,new[] {1,2,3,4,5},(_,_)=>throw new IOException("Connection failure"));
        Assert.Equal("NO_RESPONSE",(await node.SendAsync(new(1,2,"HEARTBEAT"),30,Log,default)).Result);
        var wrong=new ClusterNode(1,new[] {1,2,3,4,5},(_,_)=>Task.FromResult(new NodeReply(99,"YES")));
        Assert.Equal("ERROR",(await wrong.SendAsync(new(1,2,"PROPOSE",1,1,"Completed"),30,Log,default)).Result);
    }

    [Fact]
    public async Task TwoTcpClients_NoQuorumPreservesDatabase_RecoveryAppliesStatusAndPublishes()
    {
        string folder=Path.Combine(Path.GetTempPath(),"riot-lab7-"+Guid.NewGuid());
        using var stop=new CancellationTokenSource();
        var storage=new ReplicatedStorage(Path.Combine(folder,"primary.db"),Path.Combine(folder,"replica.db"));
        var cluster=Cluster(); var events=new PubSubSystem(output:Log,lifetime:stop.Token);
        var server=new CarService.Server.Server(new RequestHandler(storage,events,cluster),0,Log);
        var running=server.RunAsync(stop.Token);
        string Request(string op,object data)=>JsonSerializer.Serialize(new {operation=op,data});
        async Task<JsonElement> Send(string op,object data)=>JsonSerializer.Deserialize<JsonElement>(await CarService.Client.Client.SendAsync(Request(op,data),server.Port));
        try
        {
            var input=new Input {CustomerId=1,CarId=1,ServiceId=1,Description="Consensus",MechanicId=1,AssignedFrom=DateTimeOffset.UtcNow.AddMinutes(-1),AssignedUntil=DateTimeOffset.UtcNow.AddHours(1)};
            Assert.True((await Send("CreateAndAssign",input)).GetProperty("success").GetBoolean());
            await Set(cluster,5,false); await Set(cluster,4,false); await Set(cluster,3,false);
            var failed=await Send("UpdateRepairStatus",new {repairOrderId=1,status="InProgress"});
            Assert.False(failed.GetProperty("success").GetBoolean());
            using(var c=new Database(Path.Combine(folder,"primary.db")).Open()) Assert.Equal("Assigned",Assert.Single(Database.ReadOrders(c)).Status);
            await Set(cluster,3,true);
            var requests=await Task.WhenAll(Send("UpdateRepairStatus",new {repairOrderId=1,status="InProgress"}),Send("ClusterStatus",new {}));
            Assert.All(requests,response=>Assert.True(response.GetProperty("success").GetBoolean()));
            var closed=await Send("CloseRepair",new {repairOrderId=1});
            Assert.True(closed.GetProperty("consensus").GetProperty("achieved").GetBoolean());
            Assert.Equal(3,closed.GetProperty("consensus").GetProperty("yes").GetInt32());
            await events.First.WaitForIdleAsync();
            Assert.Contains(Json(events.Status()).GetProperty("notifications").EnumerateArray(),x=>x.GetString()!.Contains("RepairCompleted"));
            var bad=await Send("UpdateRepairStatus",new {repairOrderId=999,status="InProgress"});
            Assert.False(bad.GetProperty("success").GetBoolean());
        }
        finally
        {
            stop.Cancel(); await running; await Task.WhenAll(events.First.WaitForIdleAsync(),events.Second.WaitForIdleAsync());
            foreach(string file in Directory.GetFiles(folder)) File.Delete(file); Directory.Delete(folder);
        }
    }
}
