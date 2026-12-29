using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HzdTrainer;

public class TrainerException(string message) : Exception(message);

/// <summary>An attached game process, opened with read-only rights. This version has no write code.</summary>
public sealed class Game : IDisposable
{
    const uint VmRead = 0x0010, QueryInformation = 0x0400;
    const uint MemCommit = 0x1000, PageGuard = 0x100;
    const uint Writable = 0x04 | 0x08 | 0x40 | 0x80;

    [DllImport("kernel32", SetLastError = true)] static extern nint OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32")] static extern bool CloseHandle(nint handle);
    [DllImport("kernel32", SetLastError = true)]
    static extern unsafe bool ReadProcessMemory(nint process, nuint address, byte* buffer, nuint size, out nuint read);
    [DllImport("kernel32", SetLastError = true)]
    static extern nuint VirtualQueryEx(nint process, nuint address, out MemoryInfo info, nuint size);

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryInfo
    {
        public ulong BaseAddress, AllocationBase;
        public uint AllocationProtect, Partition;
        public ulong RegionSize;
        public uint State, Protect, Type, Padding;
    }

    readonly Process process;
    nint handle;

    public int Pid => process.Id;
    public ulong Base { get; }
    public ulong ModuleSize { get; }
    public string Version { get; }

    public Game(string processName)
    {
        var name = Path.GetFileNameWithoutExtension(processName);
        var found = Process.GetProcessesByName(name);
        if (found.Length == 0) throw new TrainerException("the game is not running.");
        process = found[0];
        foreach (var extra in found.Skip(1)) extra.Dispose();
        try
        {
            var module = process.MainModule ?? throw new TrainerException("the game is still starting.");
            Base = (ulong)module.BaseAddress;
            ModuleSize = (ulong)module.ModuleMemorySize;
            var v = module.FileVersionInfo;
            Version = $"{v.FileMajorPart}.{v.FileMinorPart}.{v.FileBuildPart}.{v.FilePrivatePart}";
            handle = OpenProcess(VmRead | QueryInformation, false, process.Id);
            if (handle == 0) throw new Win32Exception();
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            process.Dispose();
            throw new TrainerException($"Windows refused access or the game is still starting ({e.Message}).");
        }
        catch { process.Dispose(); throw; }
    }

    public bool Alive
    {
        get { try { return handle != 0 && !process.HasExited; } catch (Exception e) when (e is Win32Exception or InvalidOperationException) { return false; } }
    }

    public unsafe bool TryRead(ulong address, Span<byte> buffer)
    {
        fixed (byte* p = buffer)
            return ReadProcessMemory(handle, (nuint)address, p, (nuint)buffer.Length, out var got) && got == (nuint)buffer.Length;
    }

    public ulong ReadPointer(ulong address)
    {
        Span<byte> raw = stackalloc byte[8];
        if (!TryRead(address, raw)) throw new TrainerException($"could not read address 0x{address:X}.");
        return BinaryPrimitives.ReadUInt64LittleEndian(raw);
    }

    /// <summary>Read a pointer, add the next offset, repeat. No offsets means base + moduleOffset.</summary>
    public ulong Resolve(long moduleOffset, IEnumerable<long> pointerOffsets)
    {
        var address = Base + (ulong)moduleOffset;
        foreach (var offset in pointerOffsets)
        {
            var pointer = ReadPointer(address);
            if (pointer == 0) throw new TrainerException("the pointer path is empty. Load a save, or scan again.");
            address = pointer + (ulong)offset;
        }
        return address;
    }

    /// <summary>Memory the game itself can write to, which is where changing values live.</summary>
    public List<(ulong Start, ulong Size)> WritableRegions()
    {
        var regions = new List<(ulong, ulong)>();
        ulong address = 0;
        while (VirtualQueryEx(handle, (nuint)address, out var m, (nuint)Marshal.SizeOf<MemoryInfo>()) != 0)
        {
            if (m.State == MemCommit && (m.Protect & Writable) != 0 && (m.Protect & PageGuard) == 0)
                regions.Add((m.BaseAddress, m.RegionSize));
            var next = m.BaseAddress + m.RegionSize;
            if (next <= address) break;
            address = next;
        }
        return regions;
    }

    public void Dispose()
    {
        if (handle != 0) { CloseHandle(handle); handle = 0; }
        process.Dispose();
    }
}
