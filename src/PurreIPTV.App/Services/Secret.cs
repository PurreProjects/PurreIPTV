using System.Security.Cryptography;
using System.Text;

namespace PurreIPTV.App.Services;

/// <summary>
/// A playlist link usually contains a password, and so does every link inside the playlist.
/// Windows encrypts both, so only this Windows user can read them.
/// </summary>
public static class Secret
{
    public static string Protect(string text) => Convert.ToBase64String(Protect(Encoding.UTF8.GetBytes(text)));

    public static string? Unprotect(string text)
    {
        try { return Unprotect(Convert.FromBase64String(text)) is { } data ? Encoding.UTF8.GetString(data) : null; }
        catch (FormatException) { return null; }
    }

    public static byte[] Protect(byte[] data) => ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);

    public static byte[]? Unprotect(byte[] data)
    {
        try { return ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser); }
        catch (CryptographicException) { return null; }
    }
}
