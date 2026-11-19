using Cue.Domain;
using Cue.Infrastructure.Audio;
using Cue.Tests.Application;

namespace Cue.Tests.Infrastructure;

public class DeferredCaptureSourceTests
{
    [Fact]
    public void CreationDoesNotTouchTheDeviceAndStartSurfacesTheFailure()
    {
        var source = new DeferredCaptureSource(
            AudioSource.Me, () => throw new InvalidOperationException("no device"));

        Assert.Equal(AudioSource.Me, source.Source);
        Assert.Throws<InvalidOperationException>(source.Start);
    }

    [Fact]
    public void ForwardsPcmAndFailureFromTheInnerSource()
    {
        var inner = new FakeCaptureSource(AudioSource.System);
        var source = new DeferredCaptureSource(AudioSource.System, () => inner);
        var received = 0;
        Exception? failure = null;
        source.PcmAvailable += pcm => received += pcm.Length;
        source.Failed += exception => failure = exception;

        source.Start();
        inner.Emit(new short[160]);
        inner.Fail(new InvalidOperationException("gone"));

        Assert.True(inner.Started);
        Assert.Equal(160, received);
        Assert.Equal("gone", failure?.Message);
    }
}
