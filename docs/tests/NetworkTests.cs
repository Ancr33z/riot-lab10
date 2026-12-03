using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using CarService.Server;
using Xunit;
using Xunit.Abstractions;

namespace CarService.Tests;

public sealed class NetworkTests : IAsyncLifetime
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "riot10-test-" + Guid.NewGuid());
    readonly CancellationTokenSource stop = new();
    readonly ITestOutputHelper output;
    CarService.Server.Server server = null!;
    Task running = null!;
    public NetworkTests(ITestOutputHelper output) => this.output = output;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(folder);
        var storage = new ReplicatedStorage(Path.Combine(folder, "primary.db"), Path.Combine(folder, "replica.db"));
        server = new(new RequestHandler(storage), 0, _ => { });
        running = server.RunAsync(stop.Token);
        return Task.CompletedTask;
    }

    async Task<JsonElement> SendRaw(string request)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", server.Port, timeout.Token);
        using var stream = client.GetStream();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
        using var reader = new StreamReader(stream);
        await writer.WriteLineAsync(request.AsMemory(), timeout.Token);
        string? text = await reader.ReadLineAsync(timeout.Token);
        Assert.NotNull(text);
        return JsonSerializer.Deserialize<JsonElement>(text);
    }

    Task<JsonElement> Send(string operation, object? data = null) =>
        SendRaw(JsonSerializer.Serialize(new { operation, data = data ?? new { } }));
    static bool Success(JsonElement response) => response.GetProperty("success").GetBoolean();
    async Task<int> Create(string description)
    {
        var response = await Send("CreateRepairOrder", new { customerId = 1, carId = 1, serviceId = 1, description });
        Assert.True(Success(response));
        return response.GetProperty("data").GetProperty("id").GetInt32();
    }
    static object Assignment(int id) => new { repairOrderId = id, mechanicId = 1,
        assignedFrom = DateTimeOffset.UtcNow.AddMinutes(-1), assignedUntil = DateTimeOffset.UtcNow.AddHours(1) };

    [Fact, Trait("Category", "Integration")]
    public async Task OrderLifecycle_RequiresMechanicAndRejectsOverlappingAssignment()
    {
        int first = await Create("First repair"), second = await Create("Second repair");
        Assert.False(Success(await Send("UpdateRepairStatus", new { repairOrderId = first, status = "InProgress" })));
        Assert.True(Success(await Send("AssignMechanic", Assignment(first))));
        Assert.False(Success(await Send("AssignMechanic", Assignment(second))));
        Assert.True(Success(await Send("UpdateRepairStatus", new { repairOrderId = first, status = "InProgress" })));
        Assert.True(Success(await Send("CloseRepair", new { repairOrderId = first })));
        Assert.True(Success(await Send("AssignMechanic", Assignment(second))));
        var orders = (await Send("GetState")).GetProperty("data").EnumerateArray();
        Assert.Contains(orders, x => x.GetProperty("id").GetInt32() == first && x.GetProperty("status").GetString() == "Completed");
    }

    [Fact, Trait("Category", "Integration")]
    public async Task InvalidRequests_ReturnErrorsAndServerContinuesWorking()
    {
        Assert.False(Success(await SendRaw("{")));
        Assert.False(Success(await Send("UnknownOperation")));
        Assert.True(Success(await Send("GetState")));
    }

    [Fact, Trait("Category", "Load")]
    public async Task TwentyClients_PreserveOrdersAndAssignBusyMechanicOnlyOnce()
    {
        var watch = Stopwatch.StartNew();
        int[] ids = await Task.WhenAll(Enumerable.Range(0, 20).Select(async client =>
        {
            int id = await Create("Load client " + client);
            for (int request = 0; request < 9; request++)
                Assert.True(Success(await Send("GetState")));
            return id;
        }));
        var assignments = await Task.WhenAll(ids.Select(id => Send("AssignMechanic", Assignment(id))));
        watch.Stop();
        Assert.Equal(20, ids.Distinct().Count());
        Assert.Single(assignments.Where(Success));
        Assert.All(assignments.Where(r => !Success(r)), r =>
            Assert.Contains("Механик занят", r.GetProperty("message").GetString()));
        var orders = (await Send("GetState")).GetProperty("data").EnumerateArray().ToArray();
        Assert.Equal(20, orders.Length);
        Assert.All(ids, id => Assert.Contains(orders, x => x.GetProperty("id").GetInt32() == id));
        Assert.Single(orders.Where(x => x.GetProperty("status").GetString() == "Assigned"));
        output.WriteLine($"Clients=20 Requests=220 ExpectedBusyErrors=19 UnexpectedErrors=0 ElapsedMs={watch.Elapsed.TotalMilliseconds:F1} RequestsPerSecond={220 / watch.Elapsed.TotalSeconds:F1}");
    }

    public async Task DisposeAsync()
    {
        stop.Cancel();
        await running;
        stop.Dispose();
        Directory.Delete(folder, true);
    }
}
