using Microsoft.Data.Sqlite;

namespace CarService.Server;

public class Database
{
    readonly string path;
    public string PathName => path;
    public Database(string path) => this.path = Path.GetFullPath(path);

    public SqliteConnection Open(bool create = false)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = create ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite,
            ForeignKeys = true, Pooling = false, DefaultTimeout = 2
        }.ToString());
        try { connection.Open(); return connection; }
        catch { connection.Dispose(); throw; }
    }

    public void Initialize()
    {
        using var connection = Open(create: true);
        using var command = connection.CreateCommand();
        command.CommandText = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "schema.sql"));
        command.ExecuteNonQuery();
    }

    public long Revision()
    {
        using var c = Open();
        using var command = Command(c, null, "SELECT Revision FROM ReplicaState WHERE Id=1");
        return Convert.ToInt64(command.ExecuteScalar());
    }

    public long AdvanceRevision()
    {
        using var c = Open();
        using var command = Command(c, null, "UPDATE ReplicaState SET Revision=Revision+1 WHERE Id=1; SELECT Revision FROM ReplicaState WHERE Id=1");
        return Convert.ToInt64(command.ExecuteScalar());
    }

    public void CopyTo(Database target)
    {
        using var source = Open();
        using var destination = target.Open();
        source.BackupDatabase(destination); // SQLite backup API, а не копирование открытого файла.
    }

    public string Snapshot()
    {
        using var c = Open();
        var tables = new Dictionary<string, object>();
        foreach (string table in new[] { "Customers", "Cars", "Services", "Mechanics", "RepairOrders", "ReplicaState", "sqlite_sequence" })
        {
            using var command = Command(c, null, $"SELECT * FROM {table} ORDER BY 1");
            using var reader = command.ExecuteReader();
            var rows = new List<object[]>();
            while (reader.Read())
            {
                var values = new object[reader.FieldCount];
                reader.GetValues(values);
                rows.Add(values.Select(x => x is DBNull ? null! : x).ToArray());
            }
            tables[table] = rows;
        }
        return System.Text.Json.JsonSerializer.Serialize(tables);
    }

    public static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string sql,
        params (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    public static RepairOrder[] ReadOrders(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        using var command = Command(connection, transaction,
            "SELECT Id,CustomerId,CarId,ServiceId,Description,MechanicId,AssignedFrom,AssignedUntil,Status FROM RepairOrders ORDER BY Id");
        using var reader = command.ExecuteReader();
        var orders = new List<RepairOrder>();
        while (reader.Read()) orders.Add(new RepairOrder
        {
            Id = reader.GetInt32(0), CustomerId = reader.GetInt32(1), CarId = reader.GetInt32(2),
            ServiceId = reader.GetInt32(3), Description = reader.GetString(4),
            MechanicId = reader.IsDBNull(5) ? null : reader.GetInt32(5),
            AssignedFrom = reader.IsDBNull(6) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(6)),
            AssignedUntil = reader.IsDBNull(7) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(7)),
            Status = reader.GetString(8)
        });
        return orders.ToArray();
    }
}
