using Microsoft.Data.Sqlite;

namespace CarService.Server;

// Учебная модель: один сервер, два отдельных SQLite-файла и одна актуальная копия.
public class ReplicatedStorage
{
    readonly object sync = new();
    readonly Node primary;
    readonly Node replica;
    Node active;
    long latestRevision;
    bool conflict;

    public ReplicatedStorage(string primaryPath, string replicaPath, Action<string>? log = null, int assignmentDelayMs = 0)
    {
        if (Path.GetFullPath(primaryPath).Equals(Path.GetFullPath(replicaPath), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Primary и Replica должны быть разными файлами.");
        bool primaryExisted = File.Exists(primaryPath), replicaExisted = File.Exists(replicaPath);
        primary = new Node("Primary", primaryPath, assignmentDelayMs);
        replica = new Node("Replica", replicaPath, assignmentDelayMs);
        primary.Initialize(log);
        replica.Initialize(log);
        bool p = primary.Check(log), r = replica.Check(log);
        if (p && r && (!primaryExisted || !replicaExisted))
        {
            var source = primaryExisted || !replicaExisted ? primary : replica;
            var target = source == primary ? replica : primary;
            source.Database.CopyTo(target.Database);
            log?.Invoke($"INITIAL_REPLICATION {source.Name} -> {target.Name}");
        }
        long pv = p ? primary.Database.Revision() : -1, rv = r ? replica.Database.Revision() : -1;
        active = rv > pv ? replica : primary;
        latestRevision = Math.Max(0, Math.Max(pv, rv));
        // При разных версиях не перезаписываем актуальную копию старой при запуске.
        conflict = p && r && pv == rv && primary.Database.Snapshot() != replica.Database.Snapshot();
        log?.Invoke($"AUTHORITY {active.Name}, Revision={latestRevision}, Conflict={conflict}");
    }

    public Task<StorageResult> ExecuteAsync(string operation, Input data, Action<string>? log = null, CancellationToken stop = default)
    {
        lock (sync)
        {
            if (operation == "StorageStatus") return Task.FromResult(new StorageResult(Status(log), active.Name, "NOT_REQUIRED"));
            if (operation == "SetStorageAvailable")
            {
                var node = Find(data.Storage);
                node.Enabled = data.Available;
                log?.Invoke($"STATE {node.Name} {(node.Enabled ? "RESTORED" : "UNAVAILABLE")}");
                return Task.FromResult(new StorageResult(Status(log), active.Name, "NOT_REQUIRED"));
            }
            if (operation == "SynchronizeStorage")
            {
                var source = Select(log);
                var target = source == primary ? replica : primary;
                if (!target.Check(log)) throw new IOException($"{target.Name} недоступна: синхронизация невозможна.");
                log?.Invoke($"RECOVERY START {source.Name} -> {target.Name}");
                source.Database.CopyTo(target.Database);
                if (source.Database.Snapshot() != target.Database.Snapshot()) throw new IOException("Данные после синхронизации не совпали.");
                active = primary;
                conflict = false;
                log?.Invoke("RECOVERY SUCCESS Primary = Replica; active=Primary");
                return Task.FromResult(new StorageResult(Status(log), active.Name, "SUCCESS"));
            }

            var selected = Select(log);
            bool changesData = operation is "CreateRepairOrder" or "AssignMechanic" or "UpdateRepairStatus" or "CloseRepair" or "CreateAndAssign";
            string? before = changesData ? selected.Database.Snapshot() : null;
            object result;
            string replication = "NOT_REQUIRED";
            string? warning = null;
            try
            {
                log?.Invoke($"EXECUTE {selected.Name} {operation}");
                result = selected.Logic.ExecuteAsync(operation, data, log, stop).GetAwaiter().GetResult();
            }
            finally
            {
                // Даже без транзакции неудачный запрос мог уже сохранить INSERT из ЛР4.
                if (changesData && before != selected.Database.Snapshot())
                {
                    latestRevision = selected.Database.AdvanceRevision();
                    var target = selected == primary ? replica : primary;
                    if (target.Check(log))
                    {
                        try
                        {
                            log?.Invoke($"REPLICATION START {selected.Name} -> {target.Name}, Revision={latestRevision}");
                            selected.Database.CopyTo(target.Database);
                            replication = "SUCCESS";
                            log?.Invoke($"REPLICATION SUCCESS {target.Name}");
                        }
                        catch (Exception error) when (error is SqliteException or IOException)
                        {
                            replication = "FAILED";
                            warning = "Изменение сохранено, но резервная копия не обновлена: " + error.Message;
                            log?.Invoke("REPLICATION FAIL " + error.Message);
                        }
                    }
                    else
                    {
                        replication = "SKIPPED";
                        warning = $"Изменение сохранено в {selected.Name}; {target.Name} недоступна. После восстановления нужна синхронизация.";
                        log?.Invoke($"REPLICATION SKIPPED {target.Name}");
                    }
                }
            }
            return Task.FromResult(new StorageResult(result, selected.Name, replication, warning, latestRevision));
        }
    }

    Node Select(Action<string>? log)
    {
        if (conflict) throw new IOException("Копии расходятся при одинаковой версии; автоматический выбор небезопасен.");
        if (active.Check(log)) return active;
        var other = active == primary ? replica : primary;
        log?.Invoke($"FAILOVER START {active.Name} -> {other.Name}");
        if (!other.Check(log)) throw new IOException("Primary и Replica недоступны.");
        if (other.Database.Revision() < latestRevision)
            throw new IOException($"{other.Name} устарела: безопасное переключение невозможно. Восстановите актуальную копию.");
        active = other;
        log?.Invoke($"FAILOVER SUCCESS active={active.Name}");
        return active;
    }

    object Status(Action<string>? log)
    {
        bool p = primary.Check(log), r = replica.Check(log);
        return new
        {
            active = active.Name, latestRevision, conflict,
            primary = Describe(primary, p), replica = Describe(replica, r),
            consistent = p && r && primary.Database.Snapshot() == replica.Database.Snapshot()
        };
    }

    static object Describe(Node node, bool available)
    {
        if (!available) return new { state = "UNAVAILABLE", path = node.Database.PathName };
        using var c = node.Database.Open();
        return new { state = "AVAILABLE", path = node.Database.PathName, revision = node.Database.Revision(), orders = Database.ReadOrders(c) };
    }

    Node Find(string name) => name switch { "Primary" => primary, "Replica" => replica, _ => throw new ArgumentException("Укажите Primary или Replica.") };

    sealed class Node
    {
        public string Name { get; }
        public Database Database { get; }
        public BusinessLogic Logic { get; }
        public bool Enabled { get; set; } = true;
        public Node(string name, string path, int delay) { Name = name; Database = new(path); Logic = new(Database, delay); }
        public void Initialize(Action<string>? log)
        {
            try
            {
                string? directory = Path.GetDirectoryName(Database.PathName);
                if (directory != null) Directory.CreateDirectory(directory);
                Database.Initialize();
            }
            catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException)
            { log?.Invoke($"INITIALIZE FAIL {Name}: {error.Message}"); }
        }
        public bool Check(Action<string>? log)
        {
            try
            {
                if (!Enabled) { log?.Invoke($"CHECK {Name} UNAVAILABLE"); return false; }
                Database.Revision();
                using var c = Database.Open();
                using var command = Database.Command(c, null, "SELECT Id FROM RepairOrders LIMIT 1");
                command.ExecuteScalar();
                log?.Invoke($"CHECK {Name} AVAILABLE");
                return true;
            }
            catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException)
            { log?.Invoke($"CHECK {Name} UNAVAILABLE: {error.Message}"); return false; }
        }
    }
}

public record StorageResult(object Data, string Storage, string Replication, string? Warning = null, long Revision = 0);
