namespace GoIpSmsServer.Utilities;

public static class PhoneNumberNormalizer
{
    public static string Normalize(string value)
    {
        var trimmed = value.Trim();
        var result = new string(trimmed.Where((c, i) => char.IsAsciiDigit(c) || (c == '+' && i == 0)).ToArray());
        return result;
    }

    public static string Mask(string value)
    {
        if (value.Length <= 6) return new string('*', value.Length);
        var prefixLength = value.StartsWith('+') ? Math.Min(5, value.Length - 2) : Math.Min(4, value.Length - 2);
        return string.Concat(value.AsSpan(0, prefixLength), new string('*', value.Length - prefixLength - 2), value.AsSpan(value.Length - 2));
    }
}
