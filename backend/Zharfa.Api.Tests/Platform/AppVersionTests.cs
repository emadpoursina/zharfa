namespace Zharfa.Api.Tests.Platform;

using Zharfa.Api.Platform;

public class AppVersionTests
{
    [Theory]
    [InlineData("1.4.0", "1.4.0")]
    [InlineData(" 1.4.0 ", "1.4.0")]
    [InlineData("1.4.0+6f4d603e4f40", "1.4.0")]
    [InlineData("1.5.0-rc.1", "1.5.0-rc.1")]
    [InlineData("", "dev")]
    [InlineData(null, "dev")]
    public void Normalize_drops_build_metadata(string? raw, string expected)
    {
        Assert.Equal(expected, AppVersion.Normalize(raw));
    }

    [Fact]
    public void Current_is_never_empty()
    {
        Assert.False(string.IsNullOrWhiteSpace(AppVersion.Current));
    }
}
