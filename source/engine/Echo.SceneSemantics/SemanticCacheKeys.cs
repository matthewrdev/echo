using System.Security.Cryptography;
using System.Text;

namespace Echo.SceneSemantics;

public static class SemanticCacheKeys
{
    public static SemanticCacheKey? Create(string sourceHash, string model, string implementation, string algorithm, int divisor)
    {
        // Processor verifies the normalized source bytes before running stages.
        if (sourceHash.Length != 64 || sourceHash.AsSpan().IndexOfAnyExcept("0123456789abcdefABCDEF") >= 0)
        {
            return null;
        }

        var identity = FormattableString.Invariant($"v1\n{sourceHash}\n{model}\n{implementation}\n{algorithm}\n{divisor}");
        return new SemanticCacheKey(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity))));
    }
}
