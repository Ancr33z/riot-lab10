namespace CarService.Server;

public class Publisher
{
    readonly Broker[] brokers;
    public Publisher(params Broker[] brokers) => this.brokers = brokers;

    public Publication Publish(RepairEvent message, Action<string>? output = null)
    {
        Action<string> log = output ?? Console.WriteLine;
        try { message.Validate(); }
        catch (ArgumentException error) { log("Publisher FAIL " + error.Message); return new(false, null, 0, error.Message); }
        log($"Publisher PUBLISH {message.EventType} Event={message.Id}, Client={message.ClientId}");
        foreach (var broker in brokers)
        {
            try
            {
                int count = broker.Publish(message, log);
                log($"Publisher ACCEPTED Broker={broker.Name} Event={message.Id}");
                return new(true, broker.Name, count);
            }
            catch (IOException error) { log("Publisher FAIL " + error.Message); }
        }
        return new(false, null, 0, "Оба Broker недоступны. Операция БД выполнена, но событие не принято.");
    }

    public static RepairEvent[] CreateEvents(string operation, RepairOrder order, long revision, string clientId)
    {
        RepairEvent Create(string type, RepairOrder data) => new(Guid.NewGuid(), type, data.Id,
            DateTimeOffset.UtcNow, clientId, revision, data with { });
        return operation switch
        {
            "CreateRepairOrder" => new[] { Create("RepairCreated", order) },
            "AssignMechanic" => new[] { Create("MechanicAssigned", order) },
            "CloseRepair" => new[] { Create("RepairCompleted", order) },
            "CreateAndAssign" => new[] {
                Create("RepairCreated", order with { MechanicId=null, AssignedFrom=null, AssignedUntil=null, Status="Created" }),
                Create("MechanicAssigned", order) },
            _ => Array.Empty<RepairEvent>()
        };
    }
}

public record Publication(bool Accepted, string? Broker, int Recipients, string? Error = null);
