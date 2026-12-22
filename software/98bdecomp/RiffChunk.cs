using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using static System.Text.Encoding;

namespace _98bdecomp;

static class Utils
{
    public static T ReadStruct<T>(this BinaryReader reader) where T : struct
    {
        // OK to go on stack because we'll copy by value
        Span<byte> buffer = stackalloc byte[Marshal.SizeOf<T>()];
        if (reader.Read(buffer) != buffer.Length)
        {
            throw new EndOfStreamException();
        }

        return MemoryMarshal.Read<T>(buffer);
    }
}

static class Constants
{
    public const string PRIO = "PRIO";
    public const string IMAP = "IMAP";
    public const string PARA = "PARA";
    public const string RLOC = "RLOC";
    public const string SAMP = "SAMP";

    public const int SamplePageSizeInWords = 0x40000;
    public const int ParamPageSizeInWords = 0x10000;
}

class Soundbank98
{
    public readonly RiffChunk[] Chunks;
    private readonly Dictionary<string, RiffChunk> chunksById;

    public RiffChunk this[string chunkId]
    {
        get => chunksById[chunkId];
        set
        {
            var index = Array.FindIndex(Chunks, chunk => chunk.Id == chunkId);
            if (index < 0) throw new IndexOutOfRangeException("Chunk not found");
            Chunks[index] = value;
            chunksById[chunkId] = value;
        }
    }

    public Span<byte> Data => _bytes;
    private byte[] _bytes;

    public Soundbank98(byte[] bytes)
    {
        _bytes = bytes;
        List<RiffChunk> chunks = [];
        chunksById = new();

        // using BinaryReader reader = new(new MemoryStream(bytes));
        // while (reader.BaseStream.Position < reader.BaseStream.Length)
        // {
        //     RiffChunk chunk = new(reader);
        //     chunks.Add(chunk);
        //     chunksById.Add(chunk.Id, chunk);
        // }

        for (int offset = 0; offset < bytes.Length;)
        {
            RiffChunk chunk = new(bytes, ref offset);
            chunks.Add(chunk);
            chunksById.Add(chunk.Id, chunk);
        }

        Chunks = chunks.ToArray();
    }

    public void RewriteFromChunks()
    {
        using MemoryStream ms = new();
        using BinaryWriter writer = new(ms);
        foreach (var chunk in Chunks)
        {
            chunk.Write(writer);
        }
        // This doesn't actually update the chunks so they're pointing inside the big array, so this is misleading, maybe better to have a dirty flag or something
        // Or only allow you to create a new soundbank from scratch

        _bytes = ms.ToArray();
    }
}

class RiffChunk
{
    public readonly string Id;
    private readonly Memory<byte> _memory;
    public readonly int OriginalFilePositionAbsoluteBytes;
    public const int HeaderLength = 8;

    // This version is in shared memory
    public RiffChunk(byte[] bytes, ref int offset)
    {
        OriginalFilePositionAbsoluteBytes = offset;
        Id = ASCII.GetString(bytes[offset..(offset + 4)]);
        offset += 4;
        Int32 len = BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]);
        offset += sizeof(Int32);
        _memory = bytes.AsMemory()[offset..(offset + len)];
        offset += len;
    }

    // This version owns its own memory
    public RiffChunk(BinaryReader reader)
    {
        OriginalFilePositionAbsoluteBytes = (int)reader.BaseStream.Position;
        Id = ASCII.GetString(reader.ReadBytes(4));
        var len = reader.ReadInt32();
        _memory = reader.ReadBytes(len);
    }

    public RiffChunk(params RiffChunk[] concat)
    {
        using MemoryStream stream = new(concat.Sum(r => r.Data.Length));
        foreach (RiffChunk src in concat)
        {
            stream.Write(src.Data);
            Id = src.Id;
        }

        _memory = new Memory<byte>(stream.GetBuffer());
    }

    public Span<byte> Data => _memory.Span;

    public T ReadStructAtWord<T>(int offsetWords) where T : struct
    {
        return MemoryMarshal.Read<T>(Data[(offsetWords * sizeof(UInt16))..]);
    }

    public Span<T> AsSpanOf<T>() where T : struct
    {
        return MemoryMarshal.Cast<byte, T>(Data);
    }

    public void Write(BinaryWriter writer)
    {
        char[] id = Id.ToCharArray();
        Debug.Assert(id.Length == 4);
        writer.Write(id);
        writer.Write((Int32)_memory.Length);
        writer.Write(_memory.Span);
    }
}
