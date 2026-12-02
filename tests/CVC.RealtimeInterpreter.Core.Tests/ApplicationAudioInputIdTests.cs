using CVC.RealtimeInterpreter.Core.Audio;
using Xunit;

namespace CVC.RealtimeInterpreter.Core.Tests;

public sealed class ApplicationAudioInputIdTests
{
    [Fact]
    public void Round_trips_process_instance_identity()
    {
        ApplicationAudioInputId expected = new(1234, 638900000000000000);
        Assert.True(ApplicationAudioInputId.TryParse(expected.ToString(), out var actual));
        Assert.Equal(expected, actual);
        Assert.NotEqual(expected.ToString(), new ApplicationAudioInputId(1234, expected.StartTimeTicks + 1).ToString());
    }

    [Theory]
    [InlineData("microphone-endpoint")]
    [InlineData("app-audio:0:100")]
    [InlineData("app-audio:123:-1")]
    [InlineData("app-audio:123:0")]
    [InlineData("app-audio:123:100:extra")]
    [InlineData("app-audio:999999999999:100")]
    [InlineData("app-audio:123:")]
    public void Rejects_endpoints_and_invalid_process_instances(string value)
    {
        Assert.False(ApplicationAudioInputId.TryParse(value, out var result));
        Assert.Null(result);
    }
}
