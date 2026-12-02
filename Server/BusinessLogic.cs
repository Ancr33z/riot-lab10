using Microsoft.Data.Sqlite;

namespace CarService.Server;

public class BusinessLogic
{
    readonly object sync = new();
    readonly Database database;
    readonly int assignmentDelayMs;
    public BusinessLogic(Database database, int assignmentDelayMs = 0)
    {
        this.database = database;
        this.assignmentDelayMs = assignmentDelayMs;
    }

    public Task<object> ExecuteAsync(string operation, Input data, Action<string>? log = null, CancellationToken stop = default)
    {
        Validate(operation, data);
        stop.ThrowIfCancellationRequested();
        lock (sync) // Вся проверка и изменение общего состояния БД одним сервером.
        {
            log?.Invoke("LOCK " + operation);
            try
            {
                using var connection = database.Open();
                object result = operation switch
                {
                    "GetState" => Database.ReadOrders(connection),
                    "CreateRepairOrder" => Create(connection, null, data),
                    "AssignMechanic" => Assign(connection, null, data, log, stop),
                    "UpdateRepairStatus" => ChangeStatus(connection, data, false),
                    "CloseRepair" => ChangeStatus(connection, data, true),
                    "CreateAndAssign" => CreateAndAssign(connection, data, log, stop),
                    _ => throw new ArgumentException("Неизвестная операция.")
                };
                log?.Invoke("SUCCESS " + operation);
                return Task.FromResult(result);
            }
            catch { log?.Invoke("FAIL " + operation); throw; }
            finally { log?.Invoke("UNLOCK " + operation); }
        }
    }

    static void Validate(string operation, Input data)
    {
        if (operation is "CreateRepairOrder" or "CreateAndAssign")
            if (data.CustomerId <= 0 || data.CarId <= 0 || data.ServiceId <= 0 || string.IsNullOrWhiteSpace(data.Description))
                throw new ArgumentException("Нужны ID клиента, автомобиля, услуги и описание.");
        if (operation is "AssignMechanic" or "CreateAndAssign")
            if (data.MechanicId <= 0 || data.AssignedFrom == null || data.AssignedUntil == null ||
                data.AssignedFrom >= data.AssignedUntil || data.AssignedUntil <= DateTimeOffset.UtcNow)
                throw new ArgumentException("Укажите механика и корректный, ещё не завершённый период.");
        if (data.Fault is not ("none" or "after-create" or "commit")) throw new ArgumentException("Неизвестная искусственная ошибка.");
        if (data.Fault == "commit" && !data.UseTransaction) throw new ArgumentException("Ошибка COMMIT требует транзакции.");
    }

    static RepairOrder GetOrder(SqliteConnection c, SqliteTransaction? tx, int id) =>
        Database.ReadOrders(c, tx).FirstOrDefault(x => x.Id == id) ?? throw new KeyNotFoundException();

    static RepairOrder Create(SqliteConnection c, SqliteTransaction? tx, Input data)
    {
        using var command = Database.Command(c, tx, """
            INSERT INTO RepairOrders(CustomerId,CarId,ServiceId,Description) VALUES($customer,$car,$service,$description);
            SELECT last_insert_rowid();
            """, ("$customer",data.CustomerId), ("$car",data.CarId), ("$service",data.ServiceId), ("$description",data.Description));
        int id = Convert.ToInt32(command.ExecuteScalar());
        return GetOrder(c, tx, id);
    }

    RepairOrder Assign(SqliteConnection c, SqliteTransaction? tx, Input data, Action<string>? log, CancellationToken stop)
    {
        var order = GetOrder(c, tx, data.RepairOrderId);
        if (order.Status == "Completed") throw new ArgumentException("Заказ завершён.");
        if (data.AssignedUntil <= DateTimeOffset.UtcNow) throw new ArgumentException("Период назначения уже закончился.");
        using var mechanic = Database.Command(c, tx, "SELECT COUNT(*) FROM Mechanics WHERE Id=$id", ("$id",data.MechanicId));
        if (Convert.ToInt32(mechanic.ExecuteScalar()) == 0 || (assignmentDelayMs > 0 && data.MechanicId != 1))
            throw new KeyNotFoundException();
        using var available = Database.Command(c, tx, """
            SELECT COUNT(*) FROM RepairOrders
            WHERE Id<>$id AND MechanicId=$mechanic AND Status<>'Completed'
            AND AssignedFrom<$until AND $from<AssignedUntil
            """, ("$id",order.Id), ("$mechanic",data.MechanicId),
            ("$from",data.AssignedFrom!.Value.ToUnixTimeMilliseconds()), ("$until",data.AssignedUntil!.Value.ToUnixTimeMilliseconds()));
        bool busy = Convert.ToInt32(available.ExecuteScalar()) > 0;
        log?.Invoke($"CHECK_AVAILABLE AssignMechanic: Mechanic{data.MechanicId}, Order{order.Id}, Available={(busy ? 0 : 1)}");
        if (busy) throw new ArgumentException("Механик занят в выбранный период.");
        if (assignmentDelayMs > 0) Thread.Sleep(assignmentDelayMs); // Только --demo, внутри lock.
        stop.ThrowIfCancellationRequested();
        using var update = Database.Command(c, tx, """
            UPDATE RepairOrders SET MechanicId=$mechanic,AssignedFrom=$from,AssignedUntil=$until,Status='Assigned' WHERE Id=$id
            """, ("$id",order.Id), ("$mechanic",data.MechanicId),
            ("$from",data.AssignedFrom.Value.ToUnixTimeMilliseconds()), ("$until",data.AssignedUntil.Value.ToUnixTimeMilliseconds()));
        update.ExecuteNonQuery();
        return GetOrder(c, tx, order.Id);
    }

    static RepairOrder ChangeStatus(SqliteConnection c, Input data, bool close)
    {
        var order = GetOrder(c, null, data.RepairOrderId);
        if (!close)
        {
            if (data.Status != "InProgress" || order.Status == "Completed") throw new ArgumentException("Нельзя начать ремонт.");
            if (order.MechanicId == null) throw new ArgumentException("Сначала назначьте механика.");
            if (DateTimeOffset.UtcNow < order.AssignedFrom || DateTimeOffset.UtcNow >= order.AssignedUntil)
                throw new ArgumentException("Текущее время вне периода назначения.");
        }
        using var command = Database.Command(c, null, "UPDATE RepairOrders SET Status=$status WHERE Id=$id",
            ("$status",close ? "Completed" : "InProgress"), ("$id",order.Id));
        command.ExecuteNonQuery();
        return GetOrder(c, null, order.Id);
    }

    RepairOrder CreateAndAssign(SqliteConnection c, Input data, Action<string>? log, CancellationToken stop)
    {
        using var transaction = data.UseTransaction ? c.BeginTransaction() : null;
        log?.Invoke(transaction == null ? "NO_TRANSACTION CreateAndAssign" : "BEGIN CreateAndAssign");
        try
        {
            var created = Create(c, transaction, data);
            log?.Invoke($"OPERATION_1 CreateAndAssign: Order{created.Id} created");
            if (data.Fault == "after-create") throw new InvalidOperationException("Искусственная ошибка после создания заказа.");
            data.RepairOrderId = created.Id;
            var assigned = Assign(c, transaction, data, log, stop);
            log?.Invoke("OPERATION_2 CreateAndAssign: mechanic assigned");
            if (data.Fault == "commit")
            {
                // Отложенный внешний ключ проверяется SQLite именно на COMMIT.
                using var broken = Database.Command(c, transaction, "UPDATE RepairOrders SET CarId=-1 WHERE Id=$id", ("$id",created.Id));
                broken.ExecuteNonQuery();
            }
            transaction?.Commit();
            log?.Invoke(transaction == null ? "SAVED_WITHOUT_TRANSACTION CreateAndAssign" : "COMMIT CreateAndAssign");
            return assigned;
        }
        catch
        {
            if (transaction != null)
            {
                try { transaction.Rollback(); log?.Invoke("ROLLBACK CreateAndAssign"); }
                catch (SqliteException error) { log?.Invoke("ROLLBACK_ERROR " + error.Message); }
            }
            else log?.Invoke("PARTIAL_STATE_POSSIBLE CreateAndAssign");
            throw;
        }
    }
}

public record RepairOrder
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public int CarId { get; set; }
    public int ServiceId { get; set; }
    public int? MechanicId { get; set; }
    public DateTimeOffset? AssignedFrom { get; set; }
    public DateTimeOffset? AssignedUntil { get; set; }
    public string Description { get; set; } = "";
    public string Status { get; set; } = "Created";
}
