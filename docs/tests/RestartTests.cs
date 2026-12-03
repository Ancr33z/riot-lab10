using CarService.Server;
using Xunit;

namespace CarService.Tests;

public class RestartTests
{
    [Fact]
    public async Task RecreatedStorage_PreservesOrderAndAllowsNextOperation()
    {
        string folder=Path.Combine(Path.GetTempPath(),"riot8-"+Guid.NewGuid());
        Directory.CreateDirectory(folder);
        try
        {
            ReplicatedStorage Open() => new(Path.Combine(folder,"primary.db"),Path.Combine(folder,"replica.db"));
            var created=await Open().ExecuteAsync("CreateRepairOrder",new Input {CustomerId=1,CarId=1,ServiceId=1,Description="Restart test"});
            var order=Assert.IsType<RepairOrder>(created.Data);
            var assigned=await Open().ExecuteAsync("AssignMechanic",new Input {RepairOrderId=order.Id,MechanicId=1,
                AssignedFrom=DateTimeOffset.UtcNow.AddMinutes(-1),AssignedUntil=DateTimeOffset.UtcNow.AddHours(1)});
            Assert.Equal("Assigned",Assert.IsType<RepairOrder>(assigned.Data).Status);
            var closed=await Open().ExecuteAsync("CloseRepair",new Input {RepairOrderId=order.Id});
            Assert.Equal("Completed",Assert.IsType<RepairOrder>(closed.Data).Status);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(folder,true); }
    }
}
