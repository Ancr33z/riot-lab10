using System.Collections.Concurrent;

namespace CarService.Server;

public abstract class Subscriber
{
    readonly SemaphoreSlim gate = new(1, 1);
    readonly HashSet<Guid> processed = new();
    int available = 1;
    int count;
    public string Name { get; }
    public int DelayMs { get; }
    public int ProcessedCount => Volatile.Read(ref count);
    public bool Available { get => Volatile.Read(ref available) == 1; set => Volatile.Write(ref available, value ? 1 : 0); }
    protected Subscriber(string name, int delayMs = 0) { Name = name; DelayMs = delayMs; }

    public async Task HandleAsync(RepairEvent message, Action<string> log, CancellationToken stop)
    {
        await gate.WaitAsync(stop);
        try
        {
            if (processed.Contains(message.Id)) { log($"Subscriber {Name} DUPLICATE_IGNORED Event={message.Id}"); return; }
            if (!Available) throw new IOException($"Subscriber {Name} UNAVAILABLE");
            log($"Subscriber {Name} START {message.EventType} Event={message.Id}");
            await Task.Delay(DelayMs, stop);
            if (!Available) throw new IOException($"Subscriber {Name} UNAVAILABLE");
            Process(message);
            processed.Add(message.Id);
            Interlocked.Increment(ref count);
            log($"Subscriber {Name} END SUCCESS {message.EventType} Event={message.Id}");
        }
        finally { gate.Release(); }
    }

    protected abstract void Process(RepairEvent message);
}

public class LoggerSubscriber : Subscriber
{
    public ConcurrentQueue<RepairEvent> Events { get; } = new();
    public LoggerSubscriber(int delayMs = 0) : base("Logger", delayMs) { }
    protected override void Process(RepairEvent message) => Events.Enqueue(message);
}

public class MechanicSubscriber : Subscriber
{
    // Это представление состояния из событий, а не повторное изменение основной БД.
    public ConcurrentDictionary<int, RepairEvent> Orders { get; } = new();
    public MechanicSubscriber(int delayMs = 0) : base("MechanicService", delayMs) { }
    protected override void Process(RepairEvent message) =>
        Orders.AddOrUpdate(message.EntityId, message, (_, old) =>
            message.Revision > old.Revision || (message.Revision == old.Revision &&
                Array.IndexOf(RepairEvent.Types,message.EventType) > Array.IndexOf(RepairEvent.Types,old.EventType)) ? message : old);
}

public class NotificationSubscriber : Subscriber
{
    public ConcurrentQueue<string> Notifications { get; } = new();
    public NotificationSubscriber(int delayMs = 0) : base("NotificationService", delayMs) { }
    protected override void Process(RepairEvent message) => Notifications.Enqueue(
        $"Order{message.EntityId}: {message.EventType}, Client={message.ClientId}");
}

public class AnalyticsSubscriber : Subscriber
{
    public ConcurrentDictionary<string, int> Counts { get; } = new();
    public AnalyticsSubscriber() : base("AnalyticsService") { }
    protected override void Process(RepairEvent message) => Counts.AddOrUpdate(message.EventType, 1, (_, count) => count + 1);
}
