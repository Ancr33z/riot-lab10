using System.Text.Json;

namespace CarService.Client;

public static class ConsoleOutput
{
    public static void Response(string response)
    {
        using var document = JsonDocument.Parse(response);
        var root = document.RootElement;
        Console.WriteLine("\n──────── Результат ────────");
        Console.WriteLine(root.GetProperty("success").GetBoolean() ? "Запрос выполнен." : "Запрос не выполнен.");
        foreach (var property in root.EnumerateObject())
            if (property.Name != "success" && property.Value.ValueKind != JsonValueKind.Null &&
                !(property.Name == "publications" && property.Value.GetArrayLength() == 0))
                Field(property.Name, property.Value, 0);
        Console.WriteLine("──────────────────────────");
    }

    public static void Time(TimeSample sample)
    {
        Console.WriteLine("\nСинхронизация времени:");
        Console.WriteLine($"Время сервера: {sample.ServerTime.ToLocalTime():dd.MM.yyyy HH:mm:ss.fff}");
        Console.WriteLine($"Полное время запроса (RTT): {sample.RttMs:F1} мс");
        Console.WriteLine($"Оценка задержки в одну сторону: {sample.EstimatedDelayMs:F1} мс");
        Console.WriteLine($"Поправка часов: {sample.OffsetMs:F1} мс");
        Console.WriteLine($"Время после поправки: {sample.CorrectedTime.ToLocalTime():dd.MM.yyyy HH:mm:ss.fff}");
        Console.WriteLine($"Ошибка до / после: {sample.BeforeErrorMs:F1} / {sample.AfterErrorMs:F1} мс");
    }

    static void Field(string name, JsonElement value, int indent)
    {
        string pad = new(' ', indent);
        string label = Label(name);
        if (value.ValueKind == JsonValueKind.Object)
        {
            Console.WriteLine($"{pad}{label}:");
            foreach (var property in value.EnumerateObject())
                Field(property.Name, property.Value, indent + 2);
            if (!value.EnumerateObject().Any()) Console.WriteLine(pad + "  нет записей");
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            if (name == "nodes") { Nodes(value, pad); return; }
            if (value.GetArrayLength() == 0) { Console.WriteLine($"{pad}{label}: нет записей"); return; }
            if (value.EnumerateArray().All(x => x.ValueKind != JsonValueKind.Object))
            { Console.WriteLine($"{pad}{label}: {string.Join(", ", value.EnumerateArray().Select(Text))}"); return; }
            Console.WriteLine($"{pad}{label}:");
            int index = 0;
            foreach (var item in value.EnumerateArray())
            {
                Console.WriteLine($"{pad}  — Запись {++index}");
                foreach (var property in item.EnumerateObject()) Field(property.Name, property.Value, indent + 4);
            }
        }
        else Console.WriteLine($"{pad}{label}: {(name == "voteYes" ? (value.GetBoolean() ? "ЗА" : "ПРОТИВ") : Text(value))}");
    }

    static void Nodes(JsonElement nodes, string pad)
    {
        Console.WriteLine(pad + "Узлы (голос — настройка для следующего предложения):");
        Console.WriteLine(pad + "  ID  Состояние    Роль         Голос     Последнее решение");
        foreach (var node in nodes.EnumerateArray())
        {
            string vote = node.GetProperty("state").GetString() != "AVAILABLE" ? "не голосует" :
                node.GetProperty("voteYes").GetBoolean() ? "ЗА" : "ПРОТИВ";
            Console.WriteLine($"{pad}  {node.GetProperty("id"),-3} {Text(node.GetProperty("state")),-12} {Text(node.GetProperty("role")),-12} {vote,-11} {node.GetProperty("lastApplied")}");
            var repairs = node.GetProperty("repairs");
            if (repairs.EnumerateObject().Any())
                Console.WriteLine(pad + "      Принятые статусы: " + string.Join("; ", repairs.EnumerateObject().Select(x => $"заказ №{x.Name} — {Text(x.Value)}")));
        }
    }

    static string Text(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null) return "нет";
        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False) return value.GetBoolean() ? "да" : "нет";
        string text = value.ToString();
        if (value.ValueKind == JsonValueKind.String && value.TryGetDateTimeOffset(out var date))
            return date.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss");
        return text switch
        {
            "Created" => "Создан", "Assigned" => "Механик назначен", "InProgress" => "В ремонте", "Completed" => "Завершён",
            "AVAILABLE" => "Доступен", "UNAVAILABLE" => "Недоступен", "FAILED" => "Отказ",
            "LEADER" => "Leader", "FOLLOWER" => "Follower", "SUCCESS" => "Выполнено", "NOT_REQUIRED" => "Не требуется",
            "SKIPPED" => "Пропущено", "RepairCreated" => "Заказ создан", "MechanicAssigned" => "Механик назначен",
            "RepairCompleted" => "Ремонт завершён", _ => text
        };
    }

    static string Label(string name) => name switch
    {
        "data" => "Данные", "message" => "Сообщение", "storage" => "Рабочая БД", "replication" => "Обновление резервной копии",
        "warning" => "Предупреждение", "publications" => "Публикация событий", "consensus" or "lastAttempt" => "Результат голосования",
        "id" => "ID", "customerId" => "Клиент ID", "carId" => "Автомобиль ID", "serviceId" => "Услуга ID",
        "mechanicId" => "Механик ID", "assignedFrom" => "Начало назначения", "assignedUntil" => "Конец назначения",
        "description" => "Описание", "status" or "repairStatus" => "Статус ремонта", "orders" => "Заказы",
        "total" => "Всего узлов", "available" => "Доступно узлов", "majority" => "Необходимо голосов ЗА",
        "leaderId" or "knownLeader" => "Лидер ID", "achieved" => "Решение применено", "yes" => "Голосов ЗА",
        "no" => "Голосов ПРОТИВ", "noResponse" => "Без ответа / ошибка", "proposalId" => "Номер предложения",
        "orderId" => "Заказ ID", "voters" => "Узлы, проголосовавшие ЗА", "decisions" => "Принятые решения",
        "active" => "Активная копия", "latestRevision" => "Последняя версия данных", "conflict" => "Конфликт копий",
        "primary" => "Основная БД (Primary)", "replica" => "Резервная БД (Replica)", "consistent" => "Копии совпадают",
        "state" => "Состояние", "path" => "Файл БД", "revision" => "Версия данных",
        "brokers" => "Брокеры", "subscribers" => "Подписчики", "name" => "Имя", "subscriptions" => "Подписки",
        "delivered" => "Успешных доставок", "pending" => "Ожидают доставки", "eventId" => "ID события",
        "eventType" => "Событие", "subscriber" => "Подписчик", "attempts" => "Попыток доставки",
        "inFlight" => "Доставка выполняется", "delayMs" => "Задержка обработки, мс", "processedCount" => "Обработано событий",
        "analytics" => "Статистика событий", "notifications" => "Уведомления", "mechanicView" => "Состояние заказов у подписчика",
        "accepted" => "Событие принято в очередь", "broker" => "Брокер", "recipients" => "Число получателей", "error" => "Ошибка",
        "RepairCreated" => "Заказ создан", "MechanicAssigned" => "Механик назначен", "RepairCompleted" => "Ремонт завершён",
        _ => name
    };
}
