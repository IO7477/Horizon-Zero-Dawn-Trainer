using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HzdTrainer;

public class TrainerException(string message) : Exception(message);

/// <summary>An attached game process. It is opened read-only; Write asks for write access only for that one change.</summary>
public sealed class Game : IDisposable
{
    const uint VmOperation = 0x0008, VmRead = 0x0010, VmWrite = 0x0020, QueryInformation = 0x0400;
    const uint MemCommit = 0x1000, PageGuard = 0x100;
    const uint Writable = 0x04 | 0x08 | 0x40 | 0x80;

    [DllImport("kernel32", SetLastError = true)] static extern nint OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32")] static extern bool CloseHandle(nint handle);
    [DllImport("kernel32", SetLastError = true)]
    static extern unsafe bool ReadProcessMemory(nint process, nuint address, byte* buffer, nuint size, out nuint read);
    [DllImport("kernel32", SetLastError = true)]
    static extern unsafe bool WriteProcessMemory(nint process, nuint address, byte* buffer, nuint size, out nuint written);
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

    /// <summary>Changes one 4-byte value, but only if it still holds the value the user was shown.</summary>
    public unsafe void Write(ulong address, int expected, int value)
    {
        Span<byte> raw = stackalloc byte[4];
        if (!TryRead(address, raw)) throw new TrainerException("That address can no longer be read. Scan again.");
        if (BitConverter.ToInt32(raw) != expected) throw new TrainerException("The value changed in the meantime, so nothing was written. Try again.");
        var writer = OpenProcess(VmOperation | VmWrite, false, process.Id);
        if (writer == 0) throw new TrainerException($"Windows refused write access ({new Win32Exception().Message}).");
        try
        {
            if (!WriteProcessMemory(writer, (nuint)address, (byte*)&value, 4, out var written) || written != 4)
                throw new TrainerException($"The value could not be written ({new Win32Exception().Message}).");
        }
        finally { CloseHandle(writer); }
        if (!TryRead(address, raw) || BitConverter.ToInt32(raw) != value) throw new TrainerException("The game changed the value back at once. This address is probably only a copy for display.");
    }

    public static bool IsRunning(string processName)
    {
        var found = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(processName));
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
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
