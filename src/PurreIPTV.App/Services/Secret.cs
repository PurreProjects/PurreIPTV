using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace PurreIPTV.App.Services;

/// <summary>
/// A playlist link usually contains a password, and so does every link inside the playlist.
/// Windows encrypts both, so only this Windows user can read them.
/// </summary>
public static class Secret
{
    private const int TagSize = 16, NonceSize = 12;

    public static string Protect(string text) => Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(text), null, DataProtectionScope.CurrentUser));

    public static string? Unprotect(string text)
    {
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(text), null, DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is FormatException or CryptographicException) { return null; }
    }

    /// <summary>
    /// For the playlist, which can be very large. Windows only protects small pieces of data well,
    /// so the playlist gets its own random key and Windows protects that key.
    /// </summary>
    public static void WriteFile(string path, byte[] data)
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var tag = new byte[TagSize];
        var hidden = new byte[data.Length];
        using (var aes = new AesGcm(key, TagSize)) aes.Encrypt(nonce, data, hidden, tag);

        var temp = path + ".tmp";
        using (var writer = new BinaryWriter(File.Create(temp)))
        {
            var lockedKey = ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser);
            writer.Write(lockedKey.Length);
            writer.Write(lockedKey);
            writer.Write(nonce);
            writer.Write(tag);
            writer.Write(hidden);
        }
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Returns null when the file is damaged or belongs to someone else.</summary>
    public static byte[]? ReadFile(string path)
    {
        try
        {
            using var reader = new BinaryReader(File.OpenRead(path));
            var length = reader.ReadInt32();
            if (length is < 1 or > 4096) return null;
            var key = ProtectedData.Unprotect(reader.ReadBytes(length), null, DataProtectionScope.CurrentUser);
            var nonce = reader.ReadBytes(NonceSize);
            var tag = reader.ReadBytes(TagSize);
            var hidden = reader.ReadBytes((int)(reader.BaseStream.Length - reader.BaseStream.Position));
            var data = new byte[hidden.Length];
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, hidden, tag, data);
            return data;
        }
        catch (Exception e) when (e is CryptographicException or ArgumentException or EndOfStreamException) { return null; }
    }
}
