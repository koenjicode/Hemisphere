using System.Globalization;

namespace Hemisphere.Host.Memory;

/// <summary>Scans the game image for byte patterns.</summary>
internal sealed unsafe class SigScanner(nint moduleBase, nint moduleSize)
{
    public nint ModuleBase { get; } = moduleBase;

    public nint ModuleSize { get; } = moduleSize;

    public nint Scan(string pattern) =>
        TryScan(pattern, out var address) ? address : throw new KeyNotFoundException($"Pattern not found: {pattern}");

    private (nint Start, int Length)[]? _codeSections;

    public bool TryScan(string pattern, out nint address)
    {
        var (bytes, mask) = Parse(pattern);

        // Anchor on the first non-wildcard byte so IndexOf (vectorised) does most of the work.
        var anchor = Array.IndexOf(mask, true);
        if (anchor < 0)
        {
            throw new ArgumentException("Pattern has no fixed bytes.", nameof(pattern));
        }

        _codeSections ??= ReadCodeSections();
        foreach (var (sectionStart, sectionLength) in _codeSections)
        {
            var section = new ReadOnlySpan<byte>((void*)sectionStart, sectionLength);
            var offset = ScanSpan(section, bytes, mask, anchor);
            if (offset >= 0)
            {
                address = sectionStart + offset;
                return true;
            }
        }

        address = 0;
        return false;
    }

    /// <summary>Where <paramref name="pattern"/> matches, up to <paramref name="limit"/> places. For the signature check
    /// tool.</summary>
    public IReadOnlyList<nint> FindMatches(string pattern, int limit = 8)
    {
        var (bytes, mask) = Parse(pattern);
        var anchor = Array.IndexOf(mask, true);
        if (anchor < 0)
        {
            throw new ArgumentException("Pattern has no fixed bytes.", nameof(pattern));
        }

        _codeSections ??= ReadCodeSections();
        var matches = new List<nint>();
        foreach (var (sectionStart, sectionLength) in _codeSections)
        {
            var section = new ReadOnlySpan<byte>((void*)sectionStart, sectionLength);
            var from = 0;
            while (matches.Count < limit && from < section.Length)
            {
                var offset = ScanSpan(section[from..], bytes, mask, anchor);
                if (offset < 0)
                {
                    break;
                }

                matches.Add(sectionStart + from + offset);
                from += offset + 1;
            }
        }

        return matches;
    }

    /// <summary>Executable sections of the image, from the PE section table.</summary>
    private (nint Start, int Length)[] ReadCodeSections()
    {
        const uint executeFlag = 0x20000000; // IMAGE_SCN_MEM_EXECUTE
        var dos = (byte*)ModuleBase;
        var nt = dos + *(int*)(dos + 0x3C);
        var sectionCount = *(ushort*)(nt + 6);
        var optionalHeaderSize = *(ushort*)(nt + 20);
        var sections = nt + 24 + optionalHeaderSize;

        var result = new List<(nint, int)>();
        for (var i = 0; i < sectionCount; i++)
        {
            var header = sections + (i * 40);
            var virtualSize = *(uint*)(header + 8);
            var virtualAddress = *(uint*)(header + 12);
            var characteristics = *(uint*)(header + 36);
            if ((characteristics & executeFlag) != 0 && virtualSize > 0)
            {
                result.Add((ModuleBase + (nint)virtualAddress, checked((int)virtualSize)));
            }
        }

        // Fall back to the whole image if the headers look wrong.
        return result.Count > 0 ? [.. result] : [(ModuleBase, checked((int)ModuleSize))];
    }

    private static int ScanSpan(ReadOnlySpan<byte> image, byte[] bytes, bool[] mask, int anchor)
    {
        var start = 0;
        while (start <= image.Length - bytes.Length)
        {
            var found = image[(start + anchor)..].IndexOf(bytes[anchor]);
            if (found < 0)
            {
                break;
            }

            var candidate = start + found;
            if (candidate + bytes.Length > image.Length)
            {
                break;
            }

            if (Matches(image.Slice(candidate, bytes.Length), bytes, mask))
            {
                return candidate;
            }

            start = candidate + 1;
        }

        return -1;
    }

    public nint ResolveRelative(nint instruction, int operandOffset, int instructionLength)
    {
        var displacement = *(int*)(instruction + operandOffset);
        return instruction + instructionLength + displacement;
    }

    /// <summary>True when <paramref name="address"/> lies inside the game image.</summary>
    public bool Contains(nint address) => address >= ModuleBase && address < ModuleBase + ModuleSize;

    private static bool Matches(ReadOnlySpan<byte> data, byte[] bytes, bool[] mask)
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            if (mask[i] && data[i] != bytes[i])
            {
                return false;
            }
        }

        return true;
    }

    internal static (byte[] Bytes, bool[] Mask) Parse(string pattern)
    {
        var tokens = pattern.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
        {
            throw new ArgumentException("Empty pattern.", nameof(pattern));
        }

        var bytes = new byte[tokens.Length];
        var mask = new bool[tokens.Length];
        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            if (token is "?" or "??")
            {
                continue;
            }

            if (!byte.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bytes[i]))
            {
                throw new ArgumentException($"Bad pattern token '{token}'.", nameof(pattern));
            }

            mask[i] = true;
        }

        return (bytes, mask);
    }
}
