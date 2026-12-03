using System.Text.Json.Serialization;

namespace CarService.Server;

public record Decision(long ProposalId, int OrderId, string RepairStatus, int[] Voters);
public record ConsensusResult(bool Achieved, int? LeaderId, int Yes, int No, int NoResponse,
    int Majority, long ProposalId, int OrderId, string RepairStatus, string Message,
    [property: JsonIgnore] StorageResult? Applied = null);

public class ConsensusCluster
{
    readonly SemaphoreSlim gate = new(1, 1);
    readonly ClusterNode[] nodes;
    readonly List<Decision> decisions = new();
    readonly Action<string> output;
    readonly int timeoutMs;
    int? leader;
    long nextProposal;
    ConsensusResult? lastAttempt;
    public int Majority => MajorityFor(nodes.Length);
    public IReadOnlyList<ClusterNode> Nodes => Array.AsReadOnly(nodes);

    public ConsensusCluster(Action<string>? output = null, int timeoutMs = 150)
    {
        this.output = output ?? Console.WriteLine;
        this.timeoutMs = timeoutMs;
        int[] ids = { 1, 2, 3, 4, 5 };
        nodes = ids.Select(id => new ClusterNode(id, ids, RouteAsync)).ToArray();
    }

    public static int MajorityFor(int total)
    {
        if (total <= 0) throw new ArgumentException("Число узлов должно быть положительным.");
        return total / 2 + 1; // От всего фиксированного состава, не от числа доступных.
    }

    Task<NodeReply> RouteAsync(NodeMessage message, CancellationToken stop) =>
        Find(message.To).ReceiveAsync(message, stop);

    ClusterNode Find(int id) => nodes.FirstOrDefault(x=>x.Id==id) ?? throw new ArgumentException("Укажите ID узла от 1 до 5.");

    async Task CheckLockedAsync(bool forceElection, Action<string> log, CancellationToken stop)
    {
        var sender = nodes.FirstOrDefault(x=>x.Responding);
        var previous = nodes.ToDictionary(x=>x.Id,x=>x.Available);
        var replies = sender == null ? nodes.Select(x=>new NodeReply(x.Id,"NO_RESPONSE")).ToArray() :
            await Task.WhenAll(nodes.Select(x=>sender.SendAsync(new(sender.Id,x.Id,"HEARTBEAT"),timeoutMs,log,stop)));
        foreach (var reply in replies)
        {
            var node = Find(reply.NodeId);
            node.Available = reply.Result == "ALIVE";
            if (!node.Available) node.Role = "FOLLOWER";
            if (forceElection || previous[node.Id] != node.Available)
                log($"Node{node.Id} {(node.Available ? "AVAILABLE" : "FAILED")}, Role={node.Role}");
        }

        int? candidate = nodes.Where(x=>x.Available).Select(x=>(int?)x.Id).Max();
        bool changed = leader != candidate;
        if (changed || forceElection)
        {
            log(leader == null ? "ELECTION START" : "NEW ELECTION START");
            if (candidate != null)
            {
                var origin = Find(candidate.Value);
                await Task.WhenAll(nodes.Where(x=>x.Available).Select(x=>
                    origin.SendAsync(new(origin.Id,x.Id,"ELECTION"),timeoutMs,log,stop)));
            }
            leader = candidate;
            log(leader == null ? "ELECTION: нет доступных узлов" : $"Node{leader} elected as LEADER");
        }
        if (leader == null) return;
        var elected = Find(leader.Value);
        foreach (var node in nodes.Where(x=>x.Available))
        {
            if (changed || forceElection || node.KnownLeader != leader)
                await elected.SendAsync(new(elected.Id,node.Id,"LEADER",LeaderId:elected.Id),timeoutMs,log,stop);
            // Узел мог пропустить решения во время отказа. Сначала догоняет историю, затем голосует.
            if (decisions.Count > 1000 && node.LastApplied < decisions[^1].ProposalId)
                foreach (var decision in decisions)
                    await LearnAsync(elected,node,decision,log,stop);
        }
    }

    Task<NodeReply> LearnAsync(ClusterNode source,ClusterNode target,Decision decision,Action<string> log,CancellationToken stop) =>
        source.SendAsync(new(source.Id,target.Id,"COMMIT",decision.ProposalId,decision.OrderId,decision.RepairStatus,
            Voters:decision.Voters),timeoutMs,log,stop);

    public async Task CheckAsync(bool forceElection = false, CancellationToken stop = default)
    {
        await gate.WaitAsync(stop);
        try { await CheckLockedAsync(forceElection,output,stop); }
        finally { gate.Release(); }
    }

    public async Task<object> ControlAsync(string operation,Input data,CancellationToken stop = default)
    {
        await gate.WaitAsync(stop);
        try
        {
            switch(operation)
            {
                case "ClusterStatus": break;
                case "SetNodeAvailable":
                    var node=Find(data.NodeId);
                    node.Responding=data.Available;
                    output($"Node{node.Id} отвечает на heartbeat: {data.Available}");
                    await CheckLockedAsync(false,output,stop);
                    break;
                case "SetNodeVote":
                    var voter=Find(data.NodeId);
                    if(!voter.Responding) throw new ArgumentException("Недоступный узел не может голосовать.");
                    voter.VoteYes=data.Approve;
                    output($"Node{voter.Id} Vote={(data.Approve ? "YES" : "NO")}");
                    break;
                case "CheckCluster": await CheckLockedAsync(true,output,stop); break;
                default: throw new ArgumentException("Неизвестная операция узлов.");
            }
            return StatusLocked();
        }
        finally { gate.Release(); }
    }

    object StatusLocked() => new { total=nodes.Length, majority=Majority, leaderId=leader,
        available=nodes.Count(x=>x.Available), lastAttempt, decisions=decisions.ToArray(), nodes=nodes.Select(x=>x.Snapshot()).ToArray() };

    public async Task<ConsensusResult> ProposeAsync(int orderId,string repairStatus,Func<Task<StorageResult>> apply,
        Action<string>? log = null,CancellationToken stop = default)
    {
        if(orderId<=0 || repairStatus is not ("InProgress" or "Completed"))
            throw new ArgumentException("Нужны ID заказа и статус InProgress или Completed.");
        log ??= output;
        await gate.WaitAsync(stop);
        try
        {
            await CheckLockedAsync(false,log,stop);
            long proposal=++nextProposal;
            if(leader==null) return lastAttempt=new(false,null,0,0,nodes.Length,Majority,proposal,orderId,repairStatus,"Нет доступного лидера.");
            var origin=Find(leader.Value);
            log($"Leader Node{leader} PROPOSE #{proposal}: RepairStatus Order{orderId}={repairStatus}");
            var votes=await Task.WhenAll(nodes.Select(x=>origin.SendAsync(
                new(origin.Id,x.Id,"PROPOSE",proposal,orderId,repairStatus),timeoutMs,log,stop)));
            int[] yes=votes.Where(x=>x.Result=="YES").Select(x=>x.NodeId).Distinct().ToArray();
            int no=votes.Count(x=>x.Result=="NO"), absent=votes.Length-yes.Length-no;
            log($"YES={yes.Length}, NO={no}, NO_RESPONSE/ERROR={absent}, Majority={Majority}/{nodes.Length}");
            if(yes.Length<Majority)
            {
                log("CONSENSUS NOT ACHIEVED");
                return lastAttempt=new(false,leader,yes.Length,no,absent,Majority,proposal,orderId,repairStatus,"Нет необходимого большинства. Статус БД не изменён.");
            }

            StorageResult result;
            try { result=await apply(); }
            catch
            {
                lastAttempt=new(false,leader,yes.Length,no,absent,Majority,proposal,orderId,repairStatus,"Большинство получено, но операция БД завершилась ошибкой.");
                log("APPLICATION FAILED: решение не зафиксировано, состояния узлов не изменены");
                throw;
            }
            var decision=new Decision(proposal,orderId,repairStatus,yes);
            decisions.Add(decision);
            await Task.WhenAll(nodes.Where(x=>x.Available).Select(x=>LearnAsync(origin,x,decision,log,stop)));
            log($"CONSENSUS ACHIEVED: Order{orderId} RepairStatus={repairStatus}");
            return lastAttempt=new(true,leader,yes.Length,no,absent,Majority,proposal,orderId,repairStatus,"Решение принято большинством и применено.",result);
        }
        finally { gate.Release(); }
    }

    public async Task RunAsync(CancellationToken stop)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(1));
        try { while(await timer.WaitForNextTickAsync(stop)) await CheckAsync(stop:stop); }
        catch(OperationCanceledException) when(stop.IsCancellationRequested) { }
    }
}
