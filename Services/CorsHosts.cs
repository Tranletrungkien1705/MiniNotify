namespace MiniNotify.Services;

public static class CorsHosts
{
    private static readonly string[] Own = ["mininotify-take.onrender.com", "vinacore-mininotify.vercel.app"];

    public static bool Allows(string origin, bool allowLocal) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var u)
        && ((allowLocal && u.IsLoopback) || (u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && Own.Contains(u.Host)));
}
