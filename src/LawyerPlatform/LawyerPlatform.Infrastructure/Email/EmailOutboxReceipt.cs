using System.Security.Cryptography;
using System.Text;

namespace LawyerPlatform.Infrastructure.Email;

// A tombstone for replay suppression, independent of the removed notification payload.
internal sealed class EmailOutboxReceipt(string keyHash)
{
    public string KeyHash { get; } = keyHash;

    // Producers build opaque ASCII keys from event types, IDs and timestamps.
    public static string Hash(string key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.TrimEnd().ToUpperInvariant())));
}
