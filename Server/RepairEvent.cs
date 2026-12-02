namespace CarService.Server;

public record RepairEvent(Guid Id, string EventType, int EntityId, DateTimeOffset Timestamp,
    string ClientId, long Revision, RepairOrder Data)
{
    public static readonly string[] Types = { "RepairCreated", "MechanicAssigned", "RepairCompleted" };

    public void Validate()
    {
        if (Id == Guid.Empty || !Types.Contains(EventType) || EntityId <= 0 || Timestamp == default ||
            string.IsNullOrWhiteSpace(ClientId) || Data == null || Data.Id != EntityId || Revision < 0)
            throw new ArgumentException("Некорректное событие или неизвестный тип.");
    }
}
