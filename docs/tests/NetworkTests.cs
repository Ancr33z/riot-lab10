using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using CarService.Server;
using Microsoft.Data.Sqlite;
using Xunit;
using Xunit.Abstractions;

namespace CarService.Tests;

public sealed class NetworkTests : IAsyncLifetime
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "riot10-" + Guid.NewGuid());
    readonly CancellationTokenSource stop = new();
    readonly ITestOutputHelper output;
    CarService.Server.Server server = null!;
    Task running = null!;
    public NetworkTests(ITestOutputHelper output) => this.output = output;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(folder);
        var storage = new ReplicatedStorage(Path.Combine(folder, "primary.db"), Path.Combine(folder, "replica.db"));
        server = new CarService.Server.Server(new RequestHandler(storage), 0, _ => { });
        running = server.RunAsync(stop.Token);
        return Task.CompletedTask;
    }

    async Task<JsonElement> Send(string operation, object? data = null)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", server.Port, timeout.Token);
        using var stream = client.GetStream();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
        using var reader = new StreamReader(stream);
        await writer.WriteLineAsync(JsonSerializer.Serialize(new { operation, data = data ?? new { } }));
        string? text = await reader.ReadLineAsync(timeout.Token);
        Assert.NotNull(text);
        return JsonSerializer.Deserialize<JsonElement>(text);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task Tcp_OrderLifecycleAndExpectedError()
    {
        var response = await Send("CreateRepairOrder", new { customerId = 5125, carId = 1, serviceId = 1, description = "TCP test" });
        Assert.True(response.GetProperty("success").GetBoolean());
        int id = response.GetProperty("data").GetProperty("id").GetInt32();
        Assert.False((await Send("UpdateRepairStatus", new { repairOrderId = id, status = "InProgress" })).GetProperty("success").GetBoolean());
        response = await Send("AssignMechanic", new { repairOrderId = id, mechanicId = 1,
            assignedFrom = DateTimeOffset.UtcNow.AddMinutes(-1), assignedUntil = DateTimeOffset.UtcNow.AddHours(1) });
        Assert.True(response.GetProperty("success").GetBoolean());
        Assert.True((await Send("UpdateRepairStatus", new { repairOrderId = id, status = "InProgress" })).GetProperty("success").GetBoolean());
        Assert.True((await Send("CloseRepair", new { repairOrderId = id })).GetProperty("success").GetBoolean());
        var orders = (await Send("GetState")).GetProperty("data").EnumerateArray();
        Assert.Contains(orders, x => x.GetProperty("id").GetInt32() == id && x.GetProperty("status").GetString() == "Completed");
    }

    [Fact, Trait("Category", "Load")]
    public async Task Tcp_TwentyClientsPerformTwoHundredRequestsWithoutLostOrders()
    {
        var watch = Stopwatch.StartNew();
        int[] ids = await Task.WhenAll(Enumerable.Range(0, 20).Select(async client =>
        {
            var created = await Send("CreateRepairOrder", new { customerId = 1, carId = 1, serviceId = 1, description = "Load client " + client });
            Assert.True(created.GetProperty("success").GetBoolean());
            for (int request = 0; request < 9; request++)
                Assert.True((await Send("GetState")).GetProperty("success").GetBoolean());
            return created.GetProperty("data").GetProperty("id").GetInt32();
        }));
        watch.Stop();
        Assert.Equal(20, ids.Distinct().Count());
        var orders = (await Send("GetState")).GetProperty("data").EnumerateArray().ToArray();
        Assert.Equal(20, orders.Length);
        Assert.All(ids, id => Assert.Contains(orders, x => x.GetProperty("id").GetInt32() == id));
        output.WriteLine($"Clients=20 Requests=200 Errors=0 ElapsedMs={watch.Elapsed.TotalMilliseconds:F1} RequestsPerSecond={200 / watch.Elapsed.TotalSeconds:F1}");
    }

    public async Task DisposeAsync()
    {
        stop.Cancel();
        await running;
        stop.Dispose();
        SqliteConnection.ClearAllPools();
        Directory.Delete(folder, true);
    }
}
