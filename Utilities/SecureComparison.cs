using System.Security.Cryptography;
using System.Text;

namespace GoIpSmsServer.Utilities;

public static class SecureComparison
{
    public static bool Equals(string left, string right)
    {
        var leftBytes = Encoding.UTF8.GetBytes(left);
        var rightBytes = Encoding.UTF8.GetBytes(right);
        var equalLength = leftBytes.Length == rightBytes.Length;
        var paddedLength = Math.Max(leftBytes.Length, rightBytes.Length);
        Span<byte> paddedLeft = paddedLength <= 256 ? stackalloc byte[paddedLength] : new byte[paddedLength];
        Span<byte> paddedRight = paddedLength <= 256 ? stackalloc byte[paddedLength] : new byte[paddedLength];
        leftBytes.CopyTo(paddedLeft);
        rightBytes.CopyTo(paddedRight);
        return CryptographicOperations.FixedTimeEquals(paddedLeft, paddedRight) && equalLength;
    }
}
