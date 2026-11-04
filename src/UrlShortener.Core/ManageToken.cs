using System.Security.Cryptography;
using System.Text;

namespace UrlShortener.Core;

/// <summary>
/// Anonymous links have no owner, so the creator gets a random secret token instead.
/// Only its hash is stored, so a database leak doesn't expose working stats/delete links.
/// </summary>
public static class ManageToken
{
    public static string Generate() => Base64Url(RandomNumberGenerator.GetBytes(24));

    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public static bool Verify(string? token, string? expectedHash)
    {
        if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(expectedHash)) return false;
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(Hash(token)), Encoding.ASCII.GetBytes(expectedHash));
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
