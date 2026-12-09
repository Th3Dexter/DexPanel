using System.Security.Cryptography;
using System.Text;
using DexPanel.Agent.Configuration;

namespace DexPanel.Agent.Security;

/// <summary>Constant-time pairing-token comparison.</summary>
public sealed class TokenValidator
{
    private readonly byte[] _expectedHash;

    public TokenValidator(string expectedToken)
    {
        _expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(AgentConfigStore.NormalizeToken(expectedToken)));
    }

    public bool IsValid(string? candidate)
    {
        if (string.IsNullOrEmpty(candidate) || candidate.Length > 256) return false;
        // Hashing first makes the comparison length-independent.
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes(AgentConfigStore.NormalizeToken(candidate)), hash);
        return CryptographicOperations.FixedTimeEquals(hash, _expectedHash);
    }

    /// <summary>Validates an "Authorization: Bearer &lt;token&gt;" header value.</summary>
    public bool IsValidBearer(string? headerValue)
    {
        const string prefix = "Bearer ";
        if (headerValue is null || !headerValue.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        return IsValid(headerValue[prefix.Length..].Trim());
    }
}
