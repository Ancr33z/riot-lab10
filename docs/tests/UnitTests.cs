using CarService.Server;
using Xunit;

namespace CarService.Tests;

public class UnitTests
{
    [Theory]
    [InlineData(5, 3)]
    [InlineData(4, 3)]
    [InlineData(3, 2)]
    [InlineData(2, 2)]
    [InlineData(1, 1)]
    public void Majority_RequiresMoreThanHalf(int nodes, int expected) =>
        Assert.Equal(expected, ConsensusCluster.MajorityFor(nodes));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Majority_RejectsInvalidMembership(int nodes) =>
        Assert.Throws<ArgumentException>(() => ConsensusCluster.MajorityFor(nodes));

    [Theory]
    [InlineData("CreateRepairOrder", "RepairCreated")]
    [InlineData("AssignMechanic", "MechanicAssigned")]
    [InlineData("CloseRepair", "RepairCompleted")]
    public void Publisher_MapsOperationToEvent(string operation, string expected)
    {
        var order = new RepairOrder { Id = 7, Status = "Created" };
        var message = Assert.Single(Publisher.CreateEvents(operation, order, 1, "test-client"));
        Assert.Equal(expected, message.EventType);
        Assert.NotEqual(Guid.Empty, message.Id);
    }

    [Fact]
    public void Publisher_DoesNotPublishReadOperation() =>
        Assert.Empty(Publisher.CreateEvents("GetState", new RepairOrder(), 1, "test-client"));
}
