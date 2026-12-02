namespace CarService.Server;

public class Broker
{
    readonly object sync = new();
    readonly Dictionary<string, Subscriber> subscribers = new();
    readonly Dictionary<string, HashSet<string>> subscriptions = new();
    readonly Dictionary<(Guid, string), Delivery> deliveries = new();
    readonly List<Task> running = new();
    readonly CancellationToken lifetime;
    bool available = true;
    public string Name { get; }
    public bool Available { get { lock (sync) return available; } set { lock (sync) available = value; } }

    public Broker(string name, CancellationToken lifetime = default) { Name = name; this.lifetime = lifetime; }

    public void Register(Subscriber subscriber)
    {
        lock (sync)
        {
            if (!subscribers.TryAdd(subscriber.Name, subscriber)) throw new ArgumentException("Subscriber уже зарегистрирован.");
            subscriptions[subscriber.Name] = new();
        }
    }

    public void Subscribe(string subscriberName, string eventType)
    {
        lock (sync)
        {
            if (!subscribers.ContainsKey(subscriberName)) throw new ArgumentException("Subscriber не зарегистрирован.");
            if (!RepairEvent.Types.Contains(eventType)) throw new ArgumentException("Неизвестный тип события.");
            subscriptions[subscriberName].Add(eventType);
        }
    }

    public int Publish(RepairEvent message, Action<string>? output = null)
    {
        message.Validate();
        Action<string> log = output ?? Console.WriteLine;
        int recipients;
        lock (sync)
        {
            if (!available) throw new IOException($"Broker {Name} UNAVAILABLE");
            var interested = subscribers.Values.Where(x => subscriptions[x.Name].Contains(message.EventType)).ToArray();
            recipients = interested.Length;
            foreach (var subscriber in interested)
                deliveries.TryAdd((message.Id, subscriber.Name), new Delivery(message, subscriber, log));
            log($"Broker {Name} EVENT_RECEIVED {message.EventType} Event={message.Id}, Recipients={recipients}");
        }
        _ = RetryAsync(); // Публикация подтверждает постановку в очередь, не окончание обработки.
        return recipients;
    }

    public async Task RetryAsync()
    {
        Task[] batch;
        lock (sync)
        {
            if (!available) return; // Очередь остаётся в этом брокере до его восстановления.
            running.RemoveAll(x => x.IsCompleted);
            batch = deliveries.Values.Where(x => !x.Completed && !x.InFlight).Select(delivery =>
            {
                delivery.InFlight = true;
                var task = Task.Run(() => DeliverAsync(delivery));
                running.Add(task);
                return task;
            }).ToArray();
        }
        await Task.WhenAll(batch);
    }

    async Task DeliverAsync(Delivery delivery)
    {
        try
        {
            int attempt;
            lock (sync)
            {
                if (!available) return;
                attempt = ++delivery.Attempts;
            }
            delivery.Log($"Broker {Name} DELIVER {delivery.Subscriber.Name} {delivery.Message.EventType} Event={delivery.Message.Id}, Attempt={attempt}");
            await delivery.Subscriber.HandleAsync(delivery.Message, delivery.Log, lifetime);
            lock (sync) delivery.Completed = true;
            delivery.Log($"Broker {Name} DELIVERED {delivery.Subscriber.Name} Event={delivery.Message.Id}");
        }
        catch (Exception error)
        {
            delivery.Log($"Broker {Name} DELIVERY_FAILED {delivery.Subscriber.Name} Event={delivery.Message.Id}: {error.Message}; QUEUED_FOR_RETRY");
        }
        finally { lock (sync) delivery.InFlight = false; }
    }

    public async Task WaitForIdleAsync()
    {
        Task[] tasks;
        lock (sync) tasks = running.ToArray();
        await Task.WhenAll(tasks);
    }

    public object Status()
    {
        lock (sync) return new
        {
            name = Name, state = available ? "AVAILABLE" : "UNAVAILABLE",
            subscriptions = subscriptions.ToDictionary(x => x.Key, x => x.Value.ToArray()),
            delivered = deliveries.Values.Count(x => x.Completed),
            pending = deliveries.Values.Where(x => !x.Completed).Select(x => new
            { eventId = x.Message.Id, eventType = x.Message.EventType, subscriber = x.Subscriber.Name, x.Attempts, x.InFlight }).ToArray()
        };
    }

    sealed class Delivery
    {
        public RepairEvent Message { get; }
        public Subscriber Subscriber { get; }
        public Action<string> Log { get; }
        public int Attempts;
        public bool InFlight;
        public bool Completed;
        public Delivery(RepairEvent message, Subscriber subscriber, Action<string> log) { Message = message; Subscriber = subscriber; Log = log; }
    }
}
