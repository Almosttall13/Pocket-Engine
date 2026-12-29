using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Net;
using System.Net.Sockets;

namespace PocketEngine.Lan;

/// <summary>
/// Where a match is hosted, as a code a player can type: "ABCD-EFGH" is an IPv4 address, which of <see cref="Ports"/> the host listens on, and a check character that finds
/// every single wrong character and every two that were swapped. A QR code carries one for each address of the host.
/// </summary>
public static class LanCode
{
    /// <summary>The ports a host tries, in this order. They lie below the ones systems give to outgoing connections, and apart, because Windows can reserve whole ranges.</summary>
    public static readonly ImmutableArray<int> Ports = [24815, 25937, 26713, 27481, 28519, 29633, 30517, 31489];
    // No I, L, O or U. I and L are read as 1, and O as 0.
    private const string Letters = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int Length = 8;
    private const string Prefix = "POCKETENGINE:";
    /// <summary>The most addresses a QR code carries.</summary>
    public const int MostAddresses = 4;

    public static string Write(IPEndPoint host)
    {
        int port = Ports.IndexOf(host.Port);
        if (host.AddressFamily != AddressFamily.InterNetwork || port < 0) throw new ArgumentException("There is no code for " + host + ".", nameof(host));
        ulong value = (ulong)BinaryPrimitives.ReadUInt32BigEndian(host.Address.GetAddressBytes()) << 3 | (uint)port;
        var text = new char[Length + 1];
        int check = Start, at = 0;
        for (int shift = 30; shift >= 0; shift -= 5)
        {
            int digit = (int)(value >> shift) & 31;
            check = Twice(check) ^ digit;
            text[at++] = Letters[digit];
            if (at == 4) text[at++] = '-';
        }
        text[at] = Letters[Twice(check)];
        return new(text);
    }

    /// <summary>The host a typed code names, or null when it is no code. Case, spaces and dashes do not matter.</summary>
    public static IPEndPoint? Read(string? text)
    {
        ulong value = 0; int check = Start, count = 0;
        foreach (char letter in text ?? "")
        {
            if (letter is '-' or '–' or '—' || char.IsWhiteSpace(letter)) continue;
            int digit = Letters.IndexOf(char.ToUpperInvariant(letter) switch { 'I' or 'L' => '1', 'O' => '0', var other => other }, StringComparison.Ordinal);
            if (digit < 0 || ++count > Length) return null;
            check = Twice(check) ^ digit;
            if (count < Length) value = value << 5 | (uint)digit;
        }
        if (count != Length || check != 0) return null;
        var address = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(address, (uint)(value >> 3));
        return new(new IPAddress(address), Ports[(int)(value & 7)]);
    }

    /// <summary>The text of a QR code for a host that listens on all these addresses.</summary>
    public static string WriteAll(IEnumerable<IPEndPoint> hosts) => Prefix + string.Join('/', hosts.Take(MostAddresses).Select(Write));

    /// <summary>The hosts a scanned or typed text names; empty when it names none.</summary>
    public static ImmutableArray<IPEndPoint> ReadAll(string? text)
    {
        text = text?.Trim() ?? "";
        if (!text.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return Read(text) is { } one ? [one] : [];
        var hosts = text[Prefix.Length..].Split('/').Select(Read).ToArray();
        return hosts.Length > MostAddresses || hosts.Contains(null) ? [] : [.. hosts.Select(host => host!)];
    }

    /// <summary>Not 0, so that a row of zeros is no code.</summary>
    private const int Start = 1;
    /// <summary>Times two in the field of 32 elements.</summary>
    private static int Twice(int value) => (value << 1) ^ (value >= 16 ? 0b100101 : 0);
}
