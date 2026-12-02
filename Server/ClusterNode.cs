namespace CarService.Server;

public record NodeMessage(int From, int To, string Type, long ProposalId = 0,
    int OrderId = 0, string RepairStatus = "", int LeaderId = 0, int[]? Voters = null);
public record NodeReply(int NodeId, string Result, string? Error = null);

public class ClusterNode
{
    readonly object sync = new();
    readonly int[] members;
    readonly Func<NodeMessage, CancellationToken, Task<NodeReply>> transport;
    readonly Dictionary<int, string> repairs = new();
    readonly Dictionary<int, long> versions = new();
    int responding = 1;
    public int Id { get; }
    public bool Responding { get => Volatile.Read(ref responding) == 1; set => Volatile.Write(ref responding, value ? 1 : 0); }
    public bool Available { get; internal set; } = true;
    public bool VoteYes { get; internal set; } = true;
    public string Role { get; internal set; } = "FOLLOWER";
    public int? KnownLeader { get; private set; }
    public long LastApplied { get; private set; }

    public ClusterNode(int id, int[] members, Func<NodeMessage, CancellationToken, Task<NodeReply>> transport)
    {
        if (id <= 0 || members.Any(x=>x<=0) || !members.Contains(id) || members.Distinct().Count() != members.Length)
            throw new ArgumentException("Нужны уникальные положительные ID участников.");
        Id = id; this.members = members.ToArray(); this.transport = transport;
    }

    public async Task<NodeReply> SendAsync(NodeMessage message, int timeoutMs, Action<string> log, CancellationToken stop)
    {
        if (message.From != Id || !members.Contains(message.To))
            return new(message.To, "ERROR", "Неверный отправитель или получатель.");
        if (!Responding) return new(message.To, "NO_RESPONSE", $"Отправитель Node{Id} недоступен.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(timeoutMs);
        log($"Node{Id} -> Node{message.To} {message.Type}");
        try
        {
            var reply = await transport(message, timeout.Token).WaitAsync(timeout.Token);
            if (reply.NodeId != message.To) return new(message.To, "ERROR", "Ответ пришёл с неверным ID.");
            log($"Node{message.To} -> Node{Id} {reply.Result}" + (reply.Error == null ? "" : ": " + reply.Error));
            return reply;
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            log($"Node{message.To} {message.Type} TIMEOUT / NO RESPONSE");
            return new(message.To, "NO_RESPONSE");
        }
        catch (IOException error) { log($"Node{message.To} CONNECTION_ERROR {error.Message}"); return new(message.To, "NO_RESPONSE", error.Message); }
    }

    public async Task<NodeReply> ReceiveAsync(NodeMessage message, CancellationToken stop)
    {
        if (!Responding) await Task.Delay(Timeout.Infinite, stop); // Имитация прекращения ответов, а не готовый ответ FAILED.
        stop.ThrowIfCancellationRequested();
        lock (sync)
        {
            if (message.To != Id || !members.Contains(message.From)) return new(Id, "ERROR", "Неизвестный участник.");
            switch (message.Type)
            {
                case "HEARTBEAT": return new(Id, "ALIVE");
                case "ELECTION": return new(Id, "CANDIDATE");
                case "LEADER":  
                    if (message.From != message.LeaderId || !members.Contains(message.LeaderId))
                        return new(Id, "ERROR", "Неверное объявление лидера.");
                    KnownLeader = message.LeaderId;
                    Role = Id == KnownLeader ? "LEADER" : "FOLLOWER";
                    return new(Id, "LEADER_ACK");
                case "PROPOSE":
                    if (!ValidProposal(message)) return new(Id, "ERROR", "Неверное предложение или отправитель не лидер.");
                    return new(Id, VoteYes ? "YES" : "NO");
                case "COMMIT":
                    if (!ValidProposal(message) || message.Voters == null ||
                        message.Voters.Distinct().Count() < members.Length / 2 + 1 ||
                        message.Voters.Any(id => !members.Contains(id)))
                        return new(Id, "ERROR", "Нет подтверждения большинства.");
                    if (!versions.TryGetValue(message.OrderId, out long previous) || message.ProposalId > previous)
                    {
                        repairs[message.OrderId] = message.RepairStatus;
                        versions[message.OrderId] = message.ProposalId;
                        LastApplied = Math.Max(LastApplied, message.ProposalId);
                    }
                    return new(Id, "DECISION_ACK");
                default: return new(Id, "ERROR", "Неизвестный тип сообщения.");
            }
        }
    }

    bool ValidProposal(NodeMessage message) => message.From == KnownLeader && message.ProposalId > 0 &&
        message.OrderId > 0 && message.RepairStatus is "InProgress" or "Completed";

    public object Snapshot()
    {
        lock (sync) return new { id=Id, state=Available ? "AVAILABLE" : "FAILED", Role, KnownLeader,
            peers=members.Where(id=>id!=Id).ToArray(), VoteYes, LastApplied, repairs=repairs.ToDictionary(x=>x.Key,x=>x.Value) };
    }
}
