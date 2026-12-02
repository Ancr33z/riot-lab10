using System.Text.Json;
using System.Globalization;

namespace CarService.Client;

public static class RequestBuilder
{
    public static string Build(string choice)
    {
        string operation;
        object data;
        switch (choice)
        {
            case "1":
                operation = "CreateRepairOrder";
                data = new { customerId = ReadId("Клиент"), carId = ReadId("Автомобиль"),
                    serviceId = ReadId("Услуга"), description = ReadText("Описание") };
                break;
            case "2":
                operation = "AssignMechanic";
                int orderId = ReadId("Заказ"), mechanicId = ReadId("Механик");
                var assignmentPeriod = ReadPeriod();
                data = new { repairOrderId = orderId, mechanicId,
                    assignedFrom = assignmentPeriod.From, assignedUntil = assignmentPeriod.Until };
                break;
            case "3":
                operation = "UpdateRepairStatus";
                data = new { repairOrderId = ReadId("Заказ"), status = "InProgress" };
                break;
            case "4":
                operation = "CloseRepair";
                data = new { repairOrderId = ReadId("Заказ") };
                break;
            case "8":
                operation = "CreateAndAssign";
                int customerId = ReadId("Клиент"), carId = ReadId("Автомобиль"), serviceId = ReadId("Услуга");
                string description = ReadText("Описание");
                int assignedMechanicId = ReadId("Механик");
                var creationPeriod = ReadPeriod();
                data = new { customerId, carId, serviceId, description,
                    mechanicId = assignedMechanicId, assignedFrom = creationPeriod.From, assignedUntil = creationPeriod.Until,
                    useTransaction = ReadText("Транзакция: 1 — да, 0 — нет") == "1",
                    fault = ReadText("Вызвать ошибку? 1 — да, 0 — нет") == "1" ? "after-create" : "none" };
                break;
            case "9":
                operation = "StorageStatus";
                data = new { };
                break;
            case "10":
            case "11":
                operation = "SetStorageAvailable";
                data = new { storage = choice == "10" ? "Primary" : "Replica",
                    available = ReadText("Доступен? 1 — да, 0 — нет") == "1" };
                break;
            case "12":
                operation = "SynchronizeStorage";
                data = new { };
                break;
            case "13":
                operation = "EventStatus"; data = new { }; break;
            case "14":
                operation = "SetSubscriberAvailable";
                data = new { subscriber = ReadText("Имя: Logger / MechanicService / NotificationService / AnalyticsService"),
                    available = ReadText("Доступен? 1 — да, 0 — нет") == "1" };
                break;
            case "15":
                operation = "AddAnalytics"; data = new { }; break;
            case "16":
                operation = "SetBrokerAvailable";
                data = new { broker = ReadText("Broker: B1 / B2"),
                    available = ReadText("Доступен? 1 — да, 0 — нет") == "1" };
                break;
            case "17":
                operation = "RetryEvents"; data = new { }; break;
            case "18":
                operation = "ClusterStatus"; data = new { }; break;
            case "19":
                operation = "SetNodeAvailable";
                data = new { nodeId = ReadId("Узел (1..5)"), available = ReadText("Доступен? 1 — да, 0 — нет") == "1" };
                break;
            case "20":
                operation = "SetNodeVote";
                data = new { nodeId = ReadId("Узел (1..5)"), approve = ReadText("Голос: 1 — YES, 0 — NO") == "1" };
                break;
            case "21":
                operation = "CheckCluster"; data = new { }; break;
            default:
                throw new ArgumentException("Неизвестный пункт меню.");
        }
        return JsonSerializer.Serialize(new { operation, data });
    }

    static string ReadText(string label)
    {
        Console.Write(label + ": ");
        return Console.ReadLine() ?? "";
    }

    static int ReadId(string label) => int.Parse(ReadText(label + " ID"));

    static (DateTimeOffset From, DateTimeOffset Until) ReadPeriod()
    {
        var from = ReadDate("Начало", DateTimeOffset.Now);
        return (from, ReadDate("Окончание", from.AddHours(1)));
    }

    static DateTimeOffset ReadDate(string label, DateTimeOffset defaultValue)
    {
        string text = ReadText(label + $" (дд.ММ.гггг ЧЧ:мм, Enter — {defaultValue:dd.MM.yyyy HH:mm})");
        if (string.IsNullOrWhiteSpace(text)) return defaultValue;
        if (!DateTimeOffset.TryParseExact(text, "dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeLocal, out var date))
            throw new FormatException("Введите дату и время в формате дд.ММ.гггг ЧЧ:мм.");
        return date;
    }
}
