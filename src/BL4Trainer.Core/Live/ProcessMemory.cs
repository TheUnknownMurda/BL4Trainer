using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace BL4Trainer.Core.Live;

internal static partial class Native
{
    public const uint PROCESS_VM_READ = 0x0010, PROCESS_VM_WRITE = 0x0020, PROCESS_VM_OPERATION = 0x0008,
                      PROCESS_QUERY_INFORMATION = 0x0400;
    public const uint MEM_COMMIT = 0x1000, MEM_PRIVATE = 0x20000, MEM_IMAGE = 0x1000000;
    public const uint PAGE_GUARD = 0x100;

    [StructLayout(LayoutKind.Sequential)]
    public struct MEMORY_BASIC_INFORMATION
    {
        public ulong BaseAddress;
        public ulong AllocationBase;
        public uint AllocationProtect;
        public uint Alignment1;
        public ulong RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
        public uint Alignment2;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseHandle(nint handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool ReadProcessMemory(nint handle, ulong address, void* buffer, nuint size, out nuint read);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool WriteProcessMemory(nint handle, ulong address, void* buffer, nuint size, out nuint written);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial nuint VirtualQueryEx(nint handle, ulong address, out MEMORY_BASIC_INFORMATION info, nuint length);
}

/// <summary>Lecture/écriture de la mémoire du processus du jeu (aucune injection de code).</summary>
public sealed class ProcessMemory : IDisposable
{
    public const string GameProcessName = "Borderlands4";
    const ulong MinAddress = 0x10000, MaxAddress = 0x7FFF_FFFF_FFFF;

    readonly Process _process;
    public int Pid => _process.Id;
    public nint Handle { get; }
    public ulong ModuleBase { get; }
    public long ModuleSize { get; }
    public string ModulePath { get; }

    ProcessMemory(Process process, nint handle, ulong moduleBase, long moduleSize, string modulePath)
    {
        _process = process;
        Handle = handle;
        ModuleBase = moduleBase;
        ModuleSize = moduleSize;
        ModulePath = modulePath;
    }

    public bool HasExited
    {
        get { try { return _process.HasExited; } catch { return true; } }
    }

    public static ProcessMemory? Open(out string? error, string processName = GameProcessName)
    {
        error = null;
        Process? chosen = null;
        ProcessModule? module = null;
        foreach (var p in Process.GetProcessesByName(processName))
        {
            try
            {
                var m = p.MainModule;
                if (m is null) continue;
                // Le Borderlands4.exe à la racine n'est qu'un lanceur : le vrai jeu est dans OakGame\Binaries\Win64.
                bool isGame = m.FileName.Contains(@"\OakGame\", StringComparison.OrdinalIgnoreCase);
                if (chosen is null || isGame)
                {
                    chosen = p;
                    module = m;
                }
                if (isGame) break;
            }
            catch (Exception ex) { error = ex.Message; }
        }

        if (chosen is null || module is null)
        {
            error ??= "Borderlands 4 n'est pas lancé.";
            return null;
        }

        var handle = Native.OpenProcess(
            Native.PROCESS_VM_READ | Native.PROCESS_VM_WRITE | Native.PROCESS_VM_OPERATION | Native.PROCESS_QUERY_INFORMATION,
            false, chosen.Id);
        if (handle == 0)
        {
            error = $"Accès au processus refusé (code {Marshal.GetLastWin32Error()}).";
            return null;
        }
        return new ProcessMemory(chosen, handle, (ulong)module.BaseAddress, module.ModuleMemorySize, module.FileName);
    }

    public static bool IsValidPtr(ulong p) => p >= MinAddress && p < MaxAddress && (p & 7) == 0;

    public unsafe bool TryRead(ulong address, Span<byte> buffer)
    {
        if (address < MinAddress || buffer.Length == 0) return false;
        fixed (byte* b = buffer)
            return Native.ReadProcessMemory(Handle, address, b, (nuint)buffer.Length, out var n) && (int)n == buffer.Length;
    }

    public unsafe T Read<T>(ulong address) where T : unmanaged
    {
        T value = default;
        if (address >= MinAddress) Native.ReadProcessMemory(Handle, address, &value, (nuint)sizeof(T), out _);
        return value;
    }

    public ulong Ptr(ulong address) => Read<ulong>(address);

    public unsafe bool Write<T>(ulong address, T value) where T : unmanaged
    {
        if (address < MinAddress) return false;
        return Native.WriteProcessMemory(Handle, address, &value, (nuint)sizeof(T), out var n) && (int)n == sizeof(T);
    }

    /// <summary>Lit un bloc ; les pages illisibles sont laissées à zéro. Null si rien n'a pu être lu.</summary>
    public byte[]? ReadBytes(ulong address, int length)
    {
        var buf = new byte[length];
        if (TryRead(address, buf)) return buf;
        bool any = false;
        const int Page = 0x1000;
        for (int off = 0; off < length; off += Page)
        {
            int n = Math.Min(Page, length - off);
            if (TryRead(address + (ulong)off, buf.AsSpan(off, n))) any = true;
        }
        return any ? buf : null;
    }

    public string ReadLatin1(ulong address, int length)
    {
        if (length <= 0) return "";
        var buf = new byte[length];
        return TryRead(address, buf) ? Encoding.Latin1.GetString(buf) : "";
    }

    public string ReadUtf16(ulong address, int chars)
    {
        if (chars <= 0) return "";
        var buf = new byte[chars * 2];
        return TryRead(address, buf) ? Encoding.Unicode.GetString(buf) : "";
    }

    public readonly record struct Region(ulong Base, ulong Size, uint Protect, uint Type)
    {
        public bool IsReadWrite => (Protect & Native.PAGE_GUARD) == 0 && (Protect & 0xFF) is 0x04 or 0x08 or 0x40 or 0x80;
    }

    public IEnumerable<Region> Regions(ulong from = MinAddress, ulong to = MaxAddress)
    {
        ulong addr = from;
        int size = Marshal.SizeOf<Native.MEMORY_BASIC_INFORMATION>();
        while (addr < to)
        {
            if (Native.VirtualQueryEx(Handle, addr, out var mbi, (nuint)size) == 0) yield break;
            if (mbi.State == Native.MEM_COMMIT) yield return new Region(mbi.BaseAddress, mbi.RegionSize, mbi.Protect, mbi.Type);
            ulong next = mbi.BaseAddress + mbi.RegionSize;
            if (next <= addr) yield break;
            addr = next;
        }
    }

    /// <summary>Zones inscriptibles du module principal (.data / .bss) : c'est là que vivent GNames et GObjects.</summary>
    public List<(ulong Base, byte[] Data)> ReadModuleDataSections()
    {
        var list = new List<(ulong, byte[])>();
        foreach (var r in Regions(ModuleBase, ModuleBase + (ulong)ModuleSize))
        {
            if (r.Type != Native.MEM_IMAGE || !r.IsReadWrite || r.Size > 512UL << 20) continue;
            var data = ReadBytes(r.Base, (int)r.Size);
            if (data is not null) list.Add((r.Base, data));
        }
        return list;
    }

    public void Dispose()
    {
        Native.CloseHandle(Handle);
        _process.Dispose();
    }
}
