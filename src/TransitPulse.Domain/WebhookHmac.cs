using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace TransitPulse.Domain;

/// <summary>
/// HMAC-SHA256 signing for a future public webhook delivery path. Stage 5.4 keeps long polling local; this contract
/// is ready so a host with a public URL can verify payloads without changing the outbox shape.
/// </summary>
public static class WebhookHmac
{
    /// <summary>HTTP header that will carry the hex digest when webhook delivery is enabled.</summary>
    public const string HeaderName = "X-TransitPulse-Signature";

    /// <summary>Prefix written before the hex digest (<c>sha256=&lt;hex&gt;</c>).</summary>
    public const string Prefix = "sha256=";

    /// <summary>Computes <c>sha256=</c> + lowercase hex HMAC-SHA256 of <paramref name="body"/> with <paramref name="secret"/>.</summary>
    /// <param name="secret">Shared webhook secret (UTF-8 bytes).</param>
    /// <param name="body">Raw request body bytes that the receiver will verify.</param>
    /// <returns>Header value including the <see cref="Prefix"/>.</returns>
    public static string Sign(ReadOnlySpan<byte> secret, ReadOnlySpan<byte> body)
    {
        if (secret.IsEmpty)
        {
            throw new ArgumentException("Webhook HMAC secret must not be empty.", nameof(secret));
        }

        Span<byte> hash = stackalloc byte[HMACSHA256.HashSizeInBytes];
        HMACSHA256.HashData(secret, body, hash);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{Prefix}{Convert.ToHexStringLower(hash)}");
    }

    /// <summary>UTF-8 convenience overload of <see cref="Sign(ReadOnlySpan{byte}, ReadOnlySpan{byte})"/>.</summary>
    public static string Sign(string secret, string body)
    {
        ArgumentException.ThrowIfNullOrEmpty(secret);
        ArgumentNullException.ThrowIfNull(body);
        return Sign(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body));
    }

    /// <summary>
    /// Returns true when <paramref name="headerValue"/> matches a fresh signature of <paramref name="body"/>.
    /// Comparison is constant-time on the hex digest.
    /// </summary>
    public static bool Verify(string secret, string body, string? headerValue)
    {
        ArgumentException.ThrowIfNullOrEmpty(secret);
        ArgumentNullException.ThrowIfNull(body);
        if (string.IsNullOrWhiteSpace(headerValue))
        {
            return false;
        }

        var expected = Sign(secret, body);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected),
            Encoding.UTF8.GetBytes(headerValue));
    }
}
