using System;
using System.Buffers;
using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

// The pipes between the programs of Chilli, and the frames between window and session host.

static class Pipes
{
    // a pipe that only this user can open
    public static NamedPipeServerStream Server(string name)
    {
        var rules = new PipeSecurity();
        rules.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(
            name,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            0,
            0,
            rules
        );
    }
}

// Frame: type (1 byte), session id (4), length (4), then the payload. Windows and session hosts of other versions speak this
// too, so it never changes.
static class Frames
{
    const int HeadBytes = 9,
        MaxPayload = 64 * 1024 * 1024;

    // gate = the lock of this stream, so frames of several threads do not mix
    public static void Write(Stream stream, object gate, byte type, int id, ReadOnlySpan<byte> payload)
    {
        var frame = Begin(type, id, payload.Length);
        payload.CopyTo(frame.AsSpan(HeadBytes));
        End(stream, gate, frame, payload.Length);
    }

    // a borrowed buffer with the head of the frame; the payload goes behind it
    static byte[] Begin(byte type, int id, int length)
    {
        var frame = ArrayPool<byte>.Shared.Rent(HeadBytes + length);
        frame[0] = type;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(1), id);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(5), length);
        return frame;
    }

    static void End(Stream stream, object gate, byte[] frame, int length)
    {
        try
        {
            lock (gate)
            {
                stream.Write(frame, 0, HeadBytes + length);
                stream.Flush();
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(frame);
        }
    }

    // false = the other side is gone, or it does not speak this language
    public static bool Read(Stream stream, out byte type, out int id, out byte[] payload)
    {
        type = 0;
        id = 0;
        payload = null;
        Span<byte> head = stackalloc byte[HeadBytes];
        if (stream.ReadAtLeast(head, HeadBytes, false) < HeadBytes)
            return false;
        type = head[0];
        id = BinaryPrimitives.ReadInt32LittleEndian(head.Slice(1));
        int length = BinaryPrimitives.ReadInt32LittleEndian(head.Slice(5));
        if (length < 0 || length > MaxPayload)
            return false;
        payload = length == 0 ? Array.Empty<byte>() : new byte[length];
        return stream.ReadAtLeast(payload, length, false) == length;
    }
}
