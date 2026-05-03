using System.Text.Json;
using HomeCommandAgent.Shared;

namespace Shared.Tests;

public sealed class JsonTests
{
    [Fact]
    public void CommandResult_round_trips()
    {
        var result = new CommandResult(
            "cmd-1",
            true,
            "output",
            "",
            0,
            DateTimeOffset.UtcNow);

        var json = JsonSerializer.Serialize(result, JsonDefaults.Options);
        var roundTrip = JsonSerializer.Deserialize<CommandResult>(json, JsonDefaults.Options);

        Assert.Equal(result.CommandId, roundTrip?.CommandId);
        Assert.Equal(result.Output, roundTrip?.Output);
        Assert.True(roundTrip?.Success);
    }
}
