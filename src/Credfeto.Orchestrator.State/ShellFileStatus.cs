using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Credfeto.Orchestrator.State;

// What statx(2) says of a file for the shell steps: the type and permission bits, the link count, owner, group, size, the
// inode and device it is (so two names can be told apart from one file), and its access and modification times
[StructLayout(LayoutKind.Auto)]
[DebuggerDisplay("Mode={Mode}, Inode={Inode}")]
public readonly record struct ShellFileStatus(
    uint Mode,
    uint Links,
    uint Owner,
    uint Group,
    ulong Inode,
    uint DeviceMajor,
    uint DeviceMinor,
    long AccessSeconds,
    long AccessNanoseconds,
    long ModifySeconds,
    long ModifyNanoseconds
)
{
    private const uint TYPE_BITS = 0xF000;
    private const uint REGULAR_FILE = 0x8000;
    private const uint DIRECTORY = 0x4000;
    private const uint SYMBOLIC_LINK = 0xA000;
    private const uint FIFO = 0x1000;
    private const uint SOCKET = 0xC000;
    private const uint PERMISSION_BITS = 0xFFF;

    // struct statx offsets
    private const int LINKS_OFFSET = 16;
    private const int OWNER_OFFSET = 20;
    private const int GROUP_OFFSET = 24;
    private const int MODE_OFFSET = 28;
    private const int SIZE_OFFSET = 40;
    private const int INODE_OFFSET = 32;
    private const int ACCESS_OFFSET = 64;
    private const int MODIFY_OFFSET = 112;
    private const int DEVICE_MAJOR_OFFSET = 136;
    private const int DEVICE_MINOR_OFFSET = 140;
    private const int NANOSECONDS = 8;

    // The size in bytes (stx_size)
    public ulong Size { get; init; }

    public bool IsRegularFile => (this.Mode & TYPE_BITS) == REGULAR_FILE;

    public bool IsDirectory => (this.Mode & TYPE_BITS) == DIRECTORY;

    public bool IsSymbolicLink => (this.Mode & TYPE_BITS) == SYMBOLIC_LINK;

    public bool IsFifo => (this.Mode & TYPE_BITS) == FIFO;

    public bool IsSocket => (this.Mode & TYPE_BITS) == SOCKET;

    public uint Permissions => this.Mode & PERMISSION_BITS;

    // The same file: the same inode on the same device
    public bool IsSameFile(ShellFileStatus other)
    {
        return this.Inode == other.Inode
            && this.DeviceMajor == other.DeviceMajor
            && this.DeviceMinor == other.DeviceMinor;
    }

    public bool IsSameDevice(ShellFileStatus other)
    {
        return this.DeviceMajor == other.DeviceMajor && this.DeviceMinor == other.DeviceMinor;
    }

    public static ShellFileStatus From(ReadOnlySpan<byte> buffer)
    {
        return new(
            Mode: MemoryMarshal.Read<ushort>(buffer[MODE_OFFSET..]),
            Links: MemoryMarshal.Read<uint>(buffer[LINKS_OFFSET..]),
            Owner: MemoryMarshal.Read<uint>(buffer[OWNER_OFFSET..]),
            Group: MemoryMarshal.Read<uint>(buffer[GROUP_OFFSET..]),
            Inode: MemoryMarshal.Read<ulong>(buffer[INODE_OFFSET..]),
            DeviceMajor: MemoryMarshal.Read<uint>(buffer[DEVICE_MAJOR_OFFSET..]),
            DeviceMinor: MemoryMarshal.Read<uint>(buffer[DEVICE_MINOR_OFFSET..]),
            AccessSeconds: MemoryMarshal.Read<long>(buffer[ACCESS_OFFSET..]),
            AccessNanoseconds: MemoryMarshal.Read<uint>(buffer[(ACCESS_OFFSET + NANOSECONDS)..]),
            ModifySeconds: MemoryMarshal.Read<long>(buffer[MODIFY_OFFSET..]),
            ModifyNanoseconds: MemoryMarshal.Read<uint>(buffer[(MODIFY_OFFSET + NANOSECONDS)..])
        )
        {
            Size = MemoryMarshal.Read<ulong>(buffer[SIZE_OFFSET..]),
        };
    }
}
