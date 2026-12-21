namespace MutateNet.Core.Tests;

public sealed class DiskSpaceTests
{
    [Fact]
    public void A_write_to_a_full_device_is_a_full_disk()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "/dev/full is Linux only");

        IOException ex = Assert.ThrowsAny<IOException>(() => File.WriteAllBytes("/dev/full", new byte[64 * 1024]));

        Assert.True(DiskSpace.IsDiskFull(ex));
        Assert.True(DiskSpace.IsDiskFull(new InvalidOperationException("wrapped", ex)));
        Assert.True(DiskSpace.IsDiskFull(new AggregateException(ex)));
    }

    [Fact]
    public void Other_io_errors_are_not()
    {
        Assert.False(DiskSpace.IsDiskFull(new FileNotFoundException()));
        Assert.False(DiskSpace.IsDiskFull(new IOException("other")));
        Assert.False(DiskSpace.IsDiskFull(null));
    }
}
