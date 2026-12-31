using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace JsonExplorer.Core;

public enum StringKind : byte
{
    Text, Empty, Date, DateTime, Time, Uuid, Email, Url, IPv4, IPv6, Color, Numeric, Boolean, Json, Hex, Base64,
}

/// <summary>Cheap, allocation-free recognition of what a string value "means".</summary>
public static class StringClassifier
{
    public static readonly string[] Labels =
    {
        "Text", "Empty string", "Date (ISO 8601)", "Date-time (ISO 8601)", "Time", "UUID", "Email address", "URL",
        "IPv4 address", "IPv6 address", "Color (hex)", "Number stored as text", "Boolean stored as text",
        "JSON stored as text", "Hex string / hash", "Base64",
    };

    public static StringKind Classify(ReadOnlySpan<char> s)
    {
        if (s.IsEmpty) return StringKind.Empty;
        char c0 = s[0];

        if (s.Length >= 2 && ((c0 == '{' && s[^1] == '}') || (c0 == '[' && s[^1] == ']')))
            return LooksLikeJson(s) ? StringKind.Json : StringKind.Text;
        if (s.Length > 600) return StringKind.Text;

        if (s.Length == 36 && IsUuid(s)) return StringKind.Uuid;
        if (c0 == '#' && IsColor(s)) return StringKind.Color;
        if (char.IsAsciiDigit(c0))
        {
            if (IsDate(s)) return StringKind.Date;
            if (IsDateTime(s)) return StringKind.DateTime;
            if (IsTime(s)) return StringKind.Time;
        }
        if (IsHttpLike(s)) return StringKind.Url;
        if (s.Length is >= 4 and <= 254 && s.Contains('@') && IsEmail(s)) return StringKind.Email;
        if (char.IsAsciiDigit(c0) && s.Length is >= 7 and <= 15 && IsIPv4(s)) return StringKind.IPv4;
        if (s.Length is >= 2 and <= 45 && s.Contains(':') && IsIPv6(s)) return StringKind.IPv6;
        if (s.Equals("true", StringComparison.OrdinalIgnoreCase) || s.Equals("false", StringComparison.OrdinalIgnoreCase))
            return StringKind.Boolean;
        if ((char.IsAsciiDigit(c0) || c0 is '-' or '+' or '.') && char.IsAsciiDigit(s[^1])
            && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            return StringKind.Numeric;
        if (s.Length >= 16 && IsHex(s)) return StringKind.Hex;
        if (s.Length >= 24 && IsBase64(s)) return StringKind.Base64;
        return StringKind.Text;
    }

    private static bool LooksLikeJson(ReadOnlySpan<char> s)
    {
        if (s.Length > 4096) return true; // too long to validate cheaply; shape is a good enough hint
        try
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(s.ToString());
            var r = new Utf8JsonReader(bytes, true, default);
            while (r.Read()) { }
            return true;
        }
        catch (JsonException) { return false; }
    }

    private static bool Digits(ReadOnlySpan<char> s, int start, int count)
    {
        if (start + count > s.Length) return false;
        for (int i = 0; i < count; i++) if (!char.IsAsciiDigit(s[start + i])) return false;
        return true;
    }

    private static int Num(ReadOnlySpan<char> s, int start, int count)
    {
        int v = 0;
        for (int i = 0; i < count; i++) v = v * 10 + (s[start + i] - '0');
        return v;
    }

    private static bool IsDate(ReadOnlySpan<char> s)
    {
        if (s.Length != 10 || !Digits(s, 0, 4) || s[4] != '-' || !Digits(s, 5, 2) || s[7] != '-' || !Digits(s, 8, 2)) return false;
        int m = Num(s, 5, 2), d = Num(s, 8, 2);
        return m is >= 1 and <= 12 && d is >= 1 and <= 31;
    }

    private static bool IsTimePart(ReadOnlySpan<char> s, int i, bool allowZone)
    {
        if (!Digits(s, i, 2) || i + 2 >= s.Length || s[i + 2] != ':' || !Digits(s, i + 3, 2)) return false;
        if (Num(s, i, 2) > 23 || Num(s, i + 3, 2) > 59) return false;
        i += 5;
        if (i < s.Length && s[i] == ':')
        {
            if (!Digits(s, i + 1, 2) || Num(s, i + 1, 2) > 60) return false;
            i += 3;
            if (i < s.Length && (s[i] == '.' || s[i] == ','))
            {
                int j = i + 1;
                while (j < s.Length && char.IsAsciiDigit(s[j])) j++;
                if (j == i + 1) return false;
                i = j;
            }
        }
        if (i == s.Length) return true;
        if (!allowZone) return false;
        if (s[i] == 'Z' || s[i] == 'z') return i + 1 == s.Length;
        if (s[i] is '+' or '-')
        {
            if (!Digits(s, i + 1, 2)) return false;
            i += 3;
            if (i == s.Length) return true;
            if (s[i] == ':') i++;
            return Digits(s, i, 2) && i + 2 == s.Length;
        }
        return false;
    }

    private static bool IsDateTime(ReadOnlySpan<char> s) =>
        s.Length >= 16 && IsDate(s[..10]) && (s[10] == 'T' || s[10] == ' ') && IsTimePart(s, 11, true);

    private static bool IsTime(ReadOnlySpan<char> s) => s.Length >= 5 && IsTimePart(s, 0, false);

    private static bool IsUuid(ReadOnlySpan<char> s)
    {
        for (int i = 0; i < 36; i++)
        {
            if (i is 8 or 13 or 18 or 23) { if (s[i] != '-') return false; }
            else if (!Uri.IsHexDigit(s[i])) return false;
        }
        return true;
    }

    private static bool IsColor(ReadOnlySpan<char> s)
    {
        if (s.Length is not (4 or 5 or 7 or 9)) return false;
        for (int i = 1; i < s.Length; i++) if (!Uri.IsHexDigit(s[i])) return false;
        return true;
    }

    private static bool IsHttpLike(ReadOnlySpan<char> s)
    {
        if (s.Length < 8 || s.Contains(' ')) return false;
        return s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
               || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
               || s.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase)
               || s.StartsWith("ftps://", StringComparison.OrdinalIgnoreCase)
               || s.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
               || s.StartsWith("ws://", StringComparison.OrdinalIgnoreCase)
               || s.StartsWith("wss://", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsEmail(ReadOnlySpan<char> s)
    {
        int at = s.IndexOf('@');
        if (at < 1 || at != s.LastIndexOf('@') || at == s.Length - 1) return false;
        foreach (char c in s) if (char.IsWhiteSpace(c) || c is '<' or '>' or ',' or ';') return false;
        var domain = s[(at + 1)..];
        int dot = domain.LastIndexOf('.');
        return dot > 0 && dot < domain.Length - 1 && at <= 64;
    }

    private static bool IsIPv4(ReadOnlySpan<char> s)
    {
        int dots = 0;
        foreach (char c in s)
        {
            if (c == '.') dots++;
            else if (!char.IsAsciiDigit(c)) return false;
        }
        return dots == 3 && IPAddress.TryParse(s, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork;
    }

    private static bool IsIPv6(ReadOnlySpan<char> s)
    {
        int colons = 0;
        foreach (char c in s)
        {
            if (c == ':') colons++;
            else if (!(Uri.IsHexDigit(c) || c == '.')) return false;
        }
        return colons >= 2 && IPAddress.TryParse(s, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6;
    }

    private static bool IsHex(ReadOnlySpan<char> s)
    {
        if (s.Length % 2 != 0) return false;
        foreach (char c in s) if (!Uri.IsHexDigit(c)) return false;
        return true;
    }

    private static bool IsBase64(ReadOnlySpan<char> s)
    {
        if (s.Length % 4 != 0) return false;
        bool up = false, low = false, dig = false;
        int pad = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '=') { if (i < s.Length - 2) return false; pad++; }
            else if (pad > 0) return false;
            else if (char.IsAsciiLetterUpper(c)) up = true;
            else if (char.IsAsciiLetterLower(c)) low = true;
            else if (char.IsAsciiDigit(c)) dig = true;
            else if (c is not ('+' or '/' or '-' or '_')) return false;
        }
        return up && low && dig;
    }
}
