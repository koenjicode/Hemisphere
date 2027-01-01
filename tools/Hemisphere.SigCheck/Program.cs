using System.Runtime.InteropServices;
using Hemisphere.Host.Memory;
using InteropGenerator.Runtime;

namespace Hemisphere.SigCheck;

/// <summary>
/// Checks every signature Hemisphere uses (PolarisStructs and the host's GameAddresses) against a game exe on disk, and
/// optionally compares two builds. Run it after a game update, before adding the new build to SupportedGameBuilds.
/// <para>Usage: <c>Hemisphere.SigCheck &lt;exe&gt; [&lt;older exe&gt;]</c>. Exit code 0 when every signature resolves to
/// one address in the first exe, 1 otherwise.</para>
/// <para>Not covered yet: the patterns and fixed distances that hook classes scan for themselves (the Practice, pause and
/// end menus). They move into the shared lookups in step 4 of the update plan.</para>
/// </summary>
internal static unsafe class Program
{
    /// <summary>One signature in one build. Targets: the RVA each match resolves to, 0 where it resolves outside the image.</summary>
    private sealed record Result(string Source, string Name, IReadOnlyList<long> Targets)
    {
        public long Rva => Targets.Count > 0 && Targets.All(t => t == Targets[0]) ? Targets[0] : 0;
    }

    private static int Main(string[] args)
    {
        if (args.Length is < 1 or > 2)
        {
            Console.Error.WriteLine("Usage: Hemisphere.SigCheck <Polaris-Win64-Shipping.exe> [<older exe to compare with>]");
            return 2;
        }

        var current = Check(args[0]);
        var older = args.Length == 2 ? Check(args[1]) : null;
        Print(args[0], current, args.Length == 2 ? args[1] : null, older);
        return current.Results.All(static r => Status(r) is "OK" or "OK*") ? 0 : 1;
    }

    private sealed record Build(uint Timestamp, IReadOnlyList<Result> Results);

    private static Build Check(string path)
    {
        Console.WriteLine($"Checking {path} (takes a few seconds)...");
        var image = MappedImage.Load(path);
        try
        {
            var scanner = new SigScanner(image.Base, image.Size);
            var results = new List<Result>();

            foreach (var check in GameAddresses.CheckAll(scanner))
            {
                results.Add(new Result("Hemisphere", check.Name,
                    check.Targets.Select(t => t == 0 ? 0L : t - image.Base).ToList()));
            }

            foreach (var address in PolarisStructsAddresses())
            {
                var targets = scanner.FindMatches(address.String)
                    .Select(match => Follow(image, match - image.Base, address.RelativeFollowOffsets))
                    .ToList();
                results.Add(new Result("PolarisStructs", address.Name, targets));
            }

            return new Build(image.Timestamp, results);
        }
        finally
        {
            image.Dispose();
        }
    }

    /// <summary>Every PolarisStructs address, registered but not resolved.</summary>
    private static IReadOnlyList<Address> PolarisStructsAddresses()
    {
        var resolver = Resolver.GetInstance;
        if (resolver.Addresses.Count == 0)
        {
            PolarisStructs.Interop.Generated.Addresses.Register();
        }

        return resolver.Addresses.OrderBy(static a => a.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>What the PolarisStructs resolver does with a match: for each offset, follow the rel32 operand there.</summary>
    private static long Follow(MappedImage image, long rva, ushort[] offsets)
    {
        foreach (var offset in offsets)
        {
            var operand = rva + offset;
            if (operand < 0 || operand + 4 > image.Size)
            {
                return 0;
            }

            rva = operand + 4 + *(int*)(image.Base + (nint)operand);
        }

        return rva >= 0 && rva < image.Size ? rva : 0;
    }

    private static void Print(string path, Build current, string? olderPath, Build? older)
    {
        Console.WriteLine();
        Console.WriteLine($"{Path.GetFileName(path)}: game build {current.Timestamp}");
        if (older is not null)
        {
            Console.WriteLine($"compared with {Path.GetFileName(olderPath)}: game build {older.Timestamp}");
        }

        Console.WriteLine();
        var olderByName = older?.Results.ToDictionary(static r => (r.Source, r.Name));
        var problems = 0;
        foreach (var group in current.Results.GroupBy(static r => r.Source))
        {
            Console.WriteLine(group.Key);
            foreach (var result in group)
            {
                var status = Status(result);
                if (status is not ("OK" or "OK*"))
                {
                    problems++;
                }

                var line = $"  {status,-10} {result.Name,-48} {Rva(result)}";
                if (olderByName is not null && olderByName.TryGetValue((result.Source, result.Name), out var old))
                {
                    line += $"   was {Status(old)} {Rva(old)}";
                    if (old.Rva != 0 && result.Rva != 0)
                    {
                        line += $" ({result.Rva - old.Rva:+#,0;-#,0;0} bytes)";
                    }
                }

                Console.WriteLine(line);
            }

            Console.WriteLine();
        }

        Console.WriteLine(problems == 0
            ? $"All {current.Results.Count} signatures resolve to one address. OK* means several matches with the same target."
            : $"{problems} of {current.Results.Count} signatures need fixing.");
    }

    /// <summary>OK* is several matches that all resolve to the same address, such as calls to one getter.</summary>
    private static string Status(Result result) => result.Targets.Count switch
    {
        0 => "MISSING",
        _ when result.Targets.Any(static t => t == 0) => "BAD TARGET",
        _ when result.Rva == 0 => "AMBIGUOUS",
        1 => "OK",
        _ => "OK*",
    };

    private static string Rva(Result result) => result.Rva == 0 ? "" : $"+{result.Rva:X}";

    /// <summary>The exe laid out as Windows loads it: each section at its virtual address, so code that follows relative
    /// operands finds what it would in the game.</summary>
    private sealed class MappedImage : IDisposable
    {
        public nint Base { get; private init; }
        public nint Size { get; private init; }
        public uint Timestamp { get; private init; }

        public static MappedImage Load(string path)
        {
            var file = File.ReadAllBytes(path);
            var nt = BitConverter.ToInt32(file, 0x3C);
            if (BitConverter.ToUInt32(file, nt) != 0x00004550)
            {
                throw new InvalidDataException($"{path} is not a PE file.");
            }

            var sectionCount = BitConverter.ToUInt16(file, nt + 6);
            var optionalSize = BitConverter.ToUInt16(file, nt + 20);
            var optional = nt + 24;
            var sizeOfImage = BitConverter.ToUInt32(file, optional + 56);
            var sizeOfHeaders = BitConverter.ToUInt32(file, optional + 60);

            var memory = (byte*)NativeMemory.AllocZeroed(sizeOfImage);
            Marshal.Copy(file, 0, (nint)memory, (int)Math.Min(sizeOfHeaders, (uint)file.Length));
            var sections = optional + optionalSize;
            for (var i = 0; i < sectionCount; i++)
            {
                var header = sections + (i * 40);
                var virtualSize = BitConverter.ToUInt32(file, header + 8);
                var virtualAddress = BitConverter.ToUInt32(file, header + 12);
                var rawSize = BitConverter.ToUInt32(file, header + 16);
                var rawPointer = BitConverter.ToUInt32(file, header + 20);
                var length = Math.Min(rawSize, virtualSize == 0 ? rawSize : virtualSize);
                length = (uint)Math.Min(length, Math.Min(file.Length - (long)rawPointer, sizeOfImage - (long)virtualAddress));
                if (length > 0)
                {
                    Marshal.Copy(file, (int)rawPointer, (nint)(memory + virtualAddress), (int)length);
                }
            }

            return new MappedImage
            {
                Base = (nint)memory,
                Size = (nint)sizeOfImage,
                Timestamp = BitConverter.ToUInt32(file, nt + 8),
            };
        }

        public void Dispose() => NativeMemory.Free((void*)Base);
    }
}
