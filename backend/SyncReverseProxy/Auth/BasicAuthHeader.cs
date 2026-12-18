using System.Diagnostics.CodeAnalysis;
using System.Net.Http.Headers;
using System.Text;

namespace LexSyncReverseProxy.Auth;

public static class BasicAuthHeader
{
    /// <summary>
    /// Whether the Authorization header uses the Basic scheme, whatever its credentials look like.
    /// </summary>
    public static bool IsBasic(string? authorizationHeader)
    {
        return AuthenticationHeaderValue.TryParse(authorizationHeader, out var header) &&
               header.Scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Reads the username and password of a Basic Authorization header.
    /// False for any other scheme (e.g. Bearer) and for credentials that aren't base64 of <c>user:password</c>; never throws.
    /// </summary>
    public static bool TryParse(string? authorizationHeader,
        Encoding encoding,
        [NotNullWhen(true)] out string? username,
        [NotNullWhen(true)] out string? password)
    {
        username = null;
        password = null;
        if (!AuthenticationHeaderValue.TryParse(authorizationHeader, out var header)) return false;
        if (!header.Scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase)) return false;
        if (string.IsNullOrEmpty(header.Parameter)) return false;

        var bytes = new byte[header.Parameter.Length];
        if (!Convert.TryFromBase64String(header.Parameter, bytes, out var length)) return false;
        if (encoding.GetString(bytes, 0, length).Split(':') is not [var u, var p]) return false;
        if (u is "" && p is "") return false;
        username = u;
        password = p;
        return true;
    }
}
