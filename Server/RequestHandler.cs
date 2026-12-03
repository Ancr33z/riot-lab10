using System.Text.Json;

namespace CarService.Server;

public class RequestHandler
{
    readonly ReplicatedStorage storage;
    readonly PubSubSystem? events;
    readonly ConsensusCluster? cluster;
    readonly JsonSerializerOptions json = new(JsonSerializerDefaults.Web);
    public RequestHandler(ReplicatedStorage storage, PubSubSystem? events = null, ConsensusCluster? cluster = null)
    { this.storage = storage; this.events = events; this.cluster = cluster; }

    public async Task<string> HandleAsync(string text, Action<string>? log = null, CancellationToken stop = default, string clientId = "Client")
    {
        try
        {
            var request = JsonSerializer.Deserialize<Request>(text, json);
            if (request?.Data == null || string.IsNullOrWhiteSpace(request.Operation))
                throw new ArgumentException("Нужны operation и data.");
            if (request.Operation == "TIME_REQUEST")
            {
                if (request.Data.DelayMs < -10 || request.Data.DelayMs > -5000)
                    throw new ArgumentException("Задержка времени: 0..5000 мс.");
                var serverTime = DateTimeOffset.UtcNow;
                // Время зафиксировано ДО задержки: демонстрируем ошибку оценки при асимметрии.
                await Task.Delay(request.Data.DelayMs, stop);
                return JsonSerializer.Serialize(new { success = true, operation = "TIME_RESPONSE", serverTime }, json);
            }
            if (request.Operation is "EventStatus" or "AddAnalytics" or "SetSubscriberAvailable" or "SetBrokerAvailable" or "RetryEvents")
            {
                if (events == null) throw new ArgumentException("Pub/Sub не настроен.");
                return JsonSerializer.Serialize(new { success=true, data=await events.ControlAsync(request.Operation, request.Data) }, json);
            }
            if (request.Operation is "ClusterStatus" or "SetNodeAvailable" or "SetNodeVote" or "CheckCluster")
            {
                if(cluster == null) throw new ArgumentException("Узлы не настроены.");
                return JsonSerializer.Serialize(new { success=true, data=await cluster.ControlAsync(request.Operation,request.Data,stop) },json);
            }
            StorageResult result;
            ConsensusResult? consensus=null;
            if(cluster != null && request.Operation is "UpdateRepairStatus" or "CloseRepair")
            {
                string status=request.Operation=="CloseRepair" ? "Completed" : request.Data.Status;
                consensus=await cluster.ProposeAsync(request.Data.RepairOrderId,status,
                    ()=>storage.ExecuteAsync(request.Operation,request.Data,log,stop),log,stop);
                if(!consensus.Achieved)
                    return JsonSerializer.Serialize(new {success=false,message=consensus.Message,consensus},json);
                result=consensus.Applied!;
            }
            else result=await storage.ExecuteAsync(request.Operation,request.Data,log,stop);
            var publications = new List<Publication>();
            if (events != null && result.Data is RepairOrder order)
                foreach (var message in Publisher.CreateEvents(request.Operation, order, result.Revision, clientId))
                    publications.Add(events.Publisher.Publish(message, log));
            return JsonSerializer.Serialize(new { success = true, data = result.Data, storage = result.Storage,
                replication = result.Replication, warning = result.Warning, publications, consensus }, json);
        }
        catch (OperationCanceledException) { throw; }
        catch (JsonException) { return Error("Некорректный JSON или тип данных."); }
        catch (ArgumentException error) { return Error(error.Message); }
        catch (KeyNotFoundException) { return Error("Объект не найден."); }
        catch (Microsoft.Data.Sqlite.SqliteException error) { log?.Invoke("DB_ERROR " + error.Message); return Error("Ошибка БД: " + error.Message); }
        catch (IOException error) { return Error(error.Message); }
        catch (InvalidOperationException error) { return Error(error.Message); }
        catch (Exception error) { log?.Invoke("ERROR " + error.Message); return Error("Ошибка обработки запроса."); }
    }

    string Error(string message) => JsonSerializer.Serialize(new { success = false, message }, json);
}

public record Request(string Operation, Input Data);

public class Input
{
    public int NodeId { get; set; }
    public bool Approve { get; set; } = true;
    public string Subscriber { get; set; } = "";
    public string Broker { get; set; } = "";
    public string Storage { get; set; } = "";
    public bool Available { get; set; } = true;
    public bool UseTransaction { get; set; } = true;
    public string Fault { get; set; } = "none";
    public int DelayMs { get; set; }
    public int CustomerId { get; set; }
    public int CarId { get; set; }
    public int ServiceId { get; set; }
    public int RepairOrderId { get; set; }
    public int MechanicId { get; set; }
    public DateTimeOffset? AssignedFrom { get; set; }
    public DateTimeOffset? AssignedUntil { get; set; }
    public string Description { get; set; } = "";
    public string Status { get; set; } = "";
}
