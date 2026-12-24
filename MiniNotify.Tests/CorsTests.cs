using MiniNotify.Services;
using Xunit;

namespace MiniNotify.Tests;

public sealed class CorsTests
{
    [Theory]
    [InlineData("https://mininotify-take.onrender.com", false, true)]
    [InlineData("https://la-mat.onrender.com", true, false)]
    [InlineData("http://mininotify-take.onrender.com", true, false)]
    [InlineData("http://localhost:5173", true, true)]
    [InlineData("http://localhost:5173", false, false)]
    public void OnlyOwnHost_MayCallWithCookies(string origin, bool allowLocal, bool allowed) =>
        Assert.Equal(allowed, CorsHosts.Allows(origin, allowLocal));
}
