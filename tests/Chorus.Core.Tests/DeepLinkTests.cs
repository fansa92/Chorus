using Chorus.Core.Interop;
using Xunit;

namespace Chorus.Core.Tests;

public class DeepLinkTests
{
    [Fact]
    public void Parses_Clash_Install_Config()
    {
        var req = DeepLink.Parse(
            "clash://install-config?url=https%3A%2F%2Fexample.com%2Fsub%3Ftoken%3Dabc&name=%E6%9C%BA%E5%9C%BAA");
        Assert.NotNull(req);
        Assert.Equal("https://example.com/sub?token=abc", req!.Url);
        Assert.Equal("机场A", req.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("https://example.com/sub")]
    [InlineData("clash://install-config")]
    [InlineData("clash://install-config?url=ftp://example.com/x")]
    public void Rejects_Invalid(string arg) => Assert.Null(DeepLink.Parse(arg));
}
