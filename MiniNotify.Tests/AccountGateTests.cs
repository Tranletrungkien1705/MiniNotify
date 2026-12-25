using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MiniNotify.Services;
using Xunit;

namespace MiniNotify.Tests;

/// <summary>Tài khoản chưa gán tổ chức, vai máy, vai lạ bị chặn; vai đang dùng, khóa API và trang công khai giữ nguyên.</summary>
public class AccountGateTests
{
    private sealed class HeaderAuth(IOptionsMonitor<AuthenticationSchemeOptions> o, ILoggerFactory l, UrlEncoder e) : AuthenticationHandler<AuthenticationSchemeOptions>(o, l, e)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Gate", out var raw)) return Task.FromResult(AuthenticateResult.NoResult());
            var part = raw.ToString().Split('|');
            var claims = new List<Claim> { new("sub", part[0] == "service" ? Guid.Empty.ToString() : "gate"), new("name", "gate"), new("email", "gate@example.invalid") };
            if (part[0] != "") claims.Add(new("role", Uri.UnescapeDataString(part[0])));
            if (part[1] != "") claims.Add(new("tenant", part[1]));
            return Task.FromResult(AuthenticateResult.Success(new(new(new ClaimsIdentity(claims, "Gate", "name", "role")), "Gate")));
        }
    }

    [Fact]
    public async Task OnlyKnownRolesWithAnOrg_ReachInternalApi_AndPublicPagesStayOpen()
    {
        var db = Path.Combine(Path.GetTempPath(), $"mininotify_gate_{Guid.NewGuid():N}.db");
        using var root = new WebApplicationFactory<Program>();
        using var app = root.WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:DefaultConnection", $"Data Source={db}");
            b.ConfigureTestServices(s => s.AddAuthentication(o => o.DefaultScheme = o.DefaultAuthenticateScheme = o.DefaultChallengeScheme = "Gate")
                .AddScheme<AuthenticationSchemeOptions, HeaderAuth>("Gate", _ => { }));
        });
        using var http = app.CreateClient(new() { AllowAutoRedirect = false });
        async Task<HttpResponseMessage> Call(string? who, string path, bool post = false, string? key = null)
        {
            using var req = new HttpRequestMessage(post ? HttpMethod.Post : HttpMethod.Get, path);
            if (who is not null) req.Headers.Add("X-Gate", who);
            if (key is not null) req.Headers.Add("X-Api-Key", key);
            if (post) req.Content = new StringContent("{}", Encoding.UTF8, "application/json");
            return await http.SendAsync(req);
        }
        const string read = "/api/v1/templates", write = "/api/v1/templates", open = "/api/auth/session", copilot = "/api/v1/copilot/chat";

        var guestOpen = (await Call(null, open)).StatusCode;
        Assert.NotEqual(HttpStatusCode.Unauthorized, guestOpen);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Call(null, write, true)).StatusCode);
        foreach (var who in new[] { "User|CHUA-GAN", "Admin|chua-gan", "service|", "VaiLa|ACME", "|ACME" })
        {
            foreach (var res in new[] { await Call(who, read), await Call(who, write, true), await Call(who, copilot, true) })
            {
                Assert.True(res.StatusCode == HttpStatusCode.Forbidden, $"{who} {res.RequestMessage?.RequestUri}: {res.StatusCode}");
                Assert.Contains("nhờ quản trị cấp quyền", System.Text.RegularExpressions.Regex.Unescape(await res.Content.ReadAsStringAsync()));
            }
            Assert.Equal(guestOpen, (await Call(who, open)).StatusCode);
            // Trang công khai trả đúng như khách: không chặn, không lặp chuyển hướng, không thấy vai hay tổ chức của phiên bị khóa.
            foreach (var page in new[] { "/" })
            {
                var (mine, guest) = (await Call(who, page), await Call(null, page));
                Assert.Equal((guest.StatusCode, await guest.Content.ReadAsStringAsync()), (mine.StatusCode, await mine.Content.ReadAsStringAsync()));
            }
            Assert.Equal(HttpStatusCode.OK, (await Call(who, "/sso-signin?force=true")).StatusCode);   // đổi tài khoản
            Assert.Equal(HttpStatusCode.OK, (await Call(who, "/healthz")).StatusCode);
            Assert.NotEqual(HttpStatusCode.Forbidden, (await Call(who, "/api/auth/logout", true)).StatusCode);
        }
        foreach (var who in new[] { "User|VinaCore", "Sales|VinaCore", "Dealer|VinaCore", "User|", "Sales,VaiLa|", "Qu%E1%BA%A3n%20l%C3%BD|", "v%E1%BA%ADn%20h%C3%A0nh%20zns%2Fsms%2Femail|VinaCore", "marketing|VinaCore" })
            Assert.True((await Call(who, read)) is { StatusCode: HttpStatusCode.OK }, who);
        Assert.DoesNotContain((await Call("User|VinaCore", write, true)).StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
        Assert.DoesNotContain((await Call(null, "/api/v1/templates", false, "demo-notify")).StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
    }

    [Fact]
    public void GuestAndApiKeySessions_AreNotTheGatesBusiness()
    {
        Assert.False(AccountGate.IsBlocked(new ClaimsPrincipal(new ClaimsIdentity())));
    }

    [Theory]
    [InlineData("/api/public-page", false)]
    [InlineData("/api/auth/session", true)]
    public async Task OnPublicPages_BlockedAccountIsTreatedAsGuest(string path, bool keepsSession)
    {
        var ctx = new DefaultHttpContext { User = new(new ClaimsIdentity([new Claim("role", "Admin"), new Claim("tenant", "CHUA-GAN")], "x")) };
        ctx.Request.Path = path;
        (ctx.Request.Headers.Cookie, ctx.Request.Headers.Authorization) = ("vc_access_token=x", "Bearer x");
        ctx.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new AllowAnonymousAttribute()), "zztest"));
        var reached = false;
        await AccountGate.InvokeAsync(ctx, c =>
        {
            reached = true;
            Assert.Equal(keepsSession, c.User.Identity!.IsAuthenticated && c.User.HasClaim("role", "Admin"));
            Assert.Equal(keepsSession, c.Request.Cookies.ContainsKey("vc_access_token") && c.Request.Headers.ContainsKey("Authorization"));
            return Task.CompletedTask;
        });
        Assert.True(reached);
    }
}
