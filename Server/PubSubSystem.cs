namespace CarService.Server;

public class PubSubSystem
{
    readonly object sync = new();
    readonly Dictionary<string, Subscriber> subscribers = new();
    readonly Action<string> output;
    public Broker First { get; }
    public Broker Second { get; }
    public Publisher Publisher { get; }

    public PubSubSystem(bool demo = false, Action<string>? output = null, CancellationToken lifetime = default)
    {
        this.output = output ?? Console.WriteLine;
        First = new Broker("B1", lifetime);
        Second = new Broker("B2", lifetime);
        Publisher = new Publisher(First, Second);
        Add(new LoggerSubscriber(demo ? 1000 : 0), RepairEvent.Types);
        Add(new MechanicSubscriber(demo ? 3000 : 0), RepairEvent.Types);
        Add(new NotificationSubscriber(demo ? 2000 : 0), new[] { "RepairCreated", "RepairCompleted" });
    }

    void Add(Subscriber subscriber, string[] types)
    {
        lock (sync)
        {
            if (subscribers.ContainsKey(subscriber.Name)) throw new ArgumentException("Subscriber уже зарегистрирован.");
            foreach (var broker in new[] { First, Second })
            {
                broker.Register(subscriber);
                foreach (string type in types) broker.Subscribe(subscriber.Name, type);
            }
            subscribers.Add(subscriber.Name, subscriber);
            output($"SUBSCRIBED {subscriber.Name}: {string.Join(",",types)}; Brokers=B1,B2");
        }
    }

    public async Task<object> ControlAsync(string operation, Input data)
    {
        switch (operation)
        {
            case "EventStatus": return Status();
            case "AddAnalytics":
                Add(new AnalyticsSubscriber(), RepairEvent.Types);
                return Status();
            case "SetSubscriberAvailable":
                lock (sync)
                {
                    if (!subscribers.TryGetValue(data.Subscriber, out var subscriber)) throw new ArgumentException("Subscriber не зарегистрирован.");
                    subscriber.Available = data.Available;
                    output($"SUBSCRIBER_STATE {subscriber.Name} {(data.Available ? "AVAILABLE" : "UNAVAILABLE")}");
                }
                return Status();
            case "SetBrokerAvailable":
                var broker = data.Broker switch { "B1" => First, "B2" => Second, _ => throw new ArgumentException("Укажите B1 или B2.") };
                broker.Available = data.Available;
                output($"BROKER_STATE {broker.Name} {(data.Available ? "AVAILABLE" : "UNAVAILABLE")}");
                return Status();
            case "RetryEvents":
                await Task.WhenAll(First.RetryAsync(), Second.RetryAsync());
                return Status();
            default: throw new ArgumentException("Неизвестная операция Pub/Sub.");
        }
    }

    public object Status()
    {
        lock (sync) return new
        {
            brokers = new[] { First.Status(), Second.Status() },
            subscribers = subscribers.Values.Select(x => new
            { name=x.Name, state=x.Available ? "AVAILABLE" : "UNAVAILABLE", x.DelayMs, x.ProcessedCount }).ToArray(),
            analytics = subscribers.Values.OfType<AnalyticsSubscriber>().FirstOrDefault()?.Counts.ToDictionary(x=>x.Key,x=>x.Value),
            notifications = subscribers.Values.OfType<NotificationSubscriber>().Single().Notifications.ToArray(),
            mechanicView = subscribers.Values.OfType<MechanicSubscriber>().Single().Orders.ToDictionary(x=>x.Key,x=> new {x.Value.EventType,x.Value.Revision,x.Value.Data.MechanicId,x.Value.Data.Status})
        };
    }

    public async Task RunAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
                await Task.WhenAll(First.RetryAsync(), Second.RetryAsync());
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally { await Task.WhenAll(First.WaitForIdleAsync(), Second.WaitForIdleAsync()); }
    }
}
