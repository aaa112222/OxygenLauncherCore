using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Oxygen.Servers
{
    /// <summary>NBT 标签类型（Minecraft 使用的命名二进制标签格式）。</summary>
    public enum NbtType
    {
        End = 0,
        Byte = 1,
        Short = 2,
        Int = 3,
        Long = 4,
        Float = 5,
        Double = 6,
        ByteArray = 7,
        String = 8,
        List = 9,
        Compound = 10,
        IntArray = 11,
        LongArray = 12
    }

    public abstract class NbtTag
    {
        public abstract NbtType Type { get; }
    }

    public class NbtByte : NbtTag
    {
        public sbyte Value { get; set; }
        public NbtByte(sbyte value) { Value = value; }
        public override NbtType Type { get { return NbtType.Byte; } }
    }

    public class NbtShort : NbtTag
    {
        public short Value { get; set; }
        public NbtShort(short value) { Value = value; }
        public override NbtType Type { get { return NbtType.Short; } }
    }

    public class NbtInt : NbtTag
    {
        public int Value { get; set; }
        public NbtInt(int value) { Value = value; }
        public override NbtType Type { get { return NbtType.Int; } }
    }

    public class NbtLong : NbtTag
    {
        public long Value { get; set; }
        public NbtLong(long value) { Value = value; }
        public override NbtType Type { get { return NbtType.Long; } }
    }

    public class NbtFloat : NbtTag
    {
        public float Value { get; set; }
        public NbtFloat(float value) { Value = value; }
        public override NbtType Type { get { return NbtType.Float; } }
    }

    public class NbtDouble : NbtTag
    {
        public double Value { get; set; }
        public NbtDouble(double value) { Value = value; }
        public override NbtType Type { get { return NbtType.Double; } }
    }

    public class NbtString : NbtTag
    {
        public string Value { get; set; }
        public NbtString(string value) { Value = value ?? ""; }
        public override NbtType Type { get { return NbtType.String; } }
    }

    public class NbtByteArray : NbtTag
    {
        public byte[] Value { get; set; }
        public NbtByteArray(byte[] value) { Value = value ?? new byte[0]; }
        public override NbtType Type { get { return NbtType.ByteArray; } }
    }

    public class NbtIntArray : NbtTag
    {
        public int[] Value { get; set; }
        public NbtIntArray(int[] value) { Value = value ?? new int[0]; }
        public override NbtType Type { get { return NbtType.IntArray; } }
    }

    public class NbtLongArray : NbtTag
    {
        public long[] Value { get; set; }
        public NbtLongArray(long[] value) { Value = value ?? new long[0]; }
        public override NbtType Type { get { return NbtType.LongArray; } }
    }

    public class NbtList : NbtTag
    {
        public NbtType ElementType { get; set; }
        public List<NbtTag> Items { get; set; }

        public NbtList()
        {
            Items = new List<NbtTag>();
            ElementType = NbtType.Compound;
        }

        public override NbtType Type { get { return NbtType.List; } }

        public NbtList Add(NbtTag tag)
        {
            if (Items.Count == 0) ElementType = tag.Type;
            Items.Add(tag);
            return this;
        }
    }

    public class NbtCompound : NbtTag
    {
        public Dictionary<string, NbtTag> Tags { get; private set; }

        public NbtCompound()
        {
            Tags = new Dictionary<string, NbtTag>();
        }

        public override NbtType Type { get { return NbtType.Compound; } }

        public NbtTag Get(string name)
        {
            NbtTag tag;
            return name != null && Tags.TryGetValue(name, out tag) ? tag : null;
        }

        public string GetString(string name)
        {
            var tag = Get(name) as NbtString;
            return tag == null ? null : tag.Value;
        }

        public sbyte GetByte(string name)
        {
            var tag = Get(name) as NbtByte;
            return tag == null ? (sbyte)0 : tag.Value;
        }

        public int GetInt(string name)
        {
            var tag = Get(name) as NbtInt;
            return tag == null ? 0 : tag.Value;
        }

        public NbtList GetList(string name)
        {
            return Get(name) as NbtList;
        }

        public NbtCompound Set(string name, NbtTag tag)
        {
            if (name != null) Tags[name] = tag;
            return this;
        }

        public NbtCompound SetString(string name, string value)
        {
            return Set(name, new NbtString(value));
        }

        public NbtCompound SetByte(string name, sbyte value)
        {
            return Set(name, new NbtByte(value));
        }

        public NbtCompound SetList(string name, NbtList value)
        {
            return Set(name, value);
        }
    }

    /// <summary>NBT 读写（大端序，支持 gzip 压缩文件与未压缩文件）。</summary>
    public static class NbtFile
    {
        public static NbtCompound ReadGzip(string path)
        {
            using (var fs = File.OpenRead(path))
            using (var gz = new GZipStream(fs, CompressionMode.Decompress))
                return Read(gz);
        }

        public static void WriteGzip(string path, string rootName, NbtCompound root)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Util.EnsureDirectory(dir);
            using (var fs = File.Create(path))
            using (var gz = new GZipStream(fs, CompressionMode.Compress))
                Write(gz, rootName, root);
        }

        public static NbtCompound ReadRaw(string path)
        {
            using (var fs = File.OpenRead(path))
                return Read(fs);
        }

        public static void WriteRaw(string path, string rootName, NbtCompound root)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Util.EnsureDirectory(dir);
            using (var fs = File.Create(path))
                Write(fs, rootName, root);
        }

        public static NbtCompound Read(Stream stream)
        {
            var type = (NbtType)stream.ReadByte();
            if (type != NbtType.Compound) throw new InvalidDataException("NBT 根标签不是 Compound（实际 " + type + "）");
            ReadName(stream);
            return (NbtCompound)ReadPayload(stream, type);
        }

        public static void Write(Stream stream, string rootName, NbtCompound root)
        {
            stream.WriteByte((byte)NbtType.Compound);
            WriteName(stream, rootName ?? "");
            WritePayload(stream, root);
        }

        private static string ReadName(Stream s)
        {
            var len = ReadUInt16(s);
            if (len == 0) return "";
            var bytes = ReadBytes(s, len);
            return new UTF8Encoding(false).GetString(bytes);
        }

        private static void WriteName(Stream s, string name)
        {
            var bytes = new UTF8Encoding(false).GetBytes(name ?? "");
            WriteUInt16(s, (ushort)bytes.Length);
            s.Write(bytes, 0, bytes.Length);
        }

        private static NbtTag ReadPayload(Stream s, NbtType type)
        {
            switch (type)
            {
                case NbtType.Byte:
                    return new NbtByte((sbyte)s.ReadByte());

                case NbtType.Short:
                    return new NbtShort((short)ReadUInt16(s));

                case NbtType.Int:
                    return new NbtInt(ReadInt32(s));

                case NbtType.Long:
                    return new NbtLong(ReadInt64(s));

                case NbtType.Float:
                    return new NbtFloat(BitConverter.ToSingle(ReadBytes(s, 4), 0));

                case NbtType.Double:
                    return new NbtDouble(BitConverter.ToDouble(ReadBytes(s, 8), 0));

                case NbtType.ByteArray:
                    return new NbtByteArray(ReadBytes(s, ReadInt32(s)));

                case NbtType.String:
                    {
                        var len = ReadUInt16(s);
                        return new NbtString(len == 0 ? "" : new UTF8Encoding(false).GetString(ReadBytes(s, len)));
                    }

                case NbtType.List:
                    {
                        var elementType = (NbtType)(sbyte)s.ReadByte();
                        var count = ReadInt32(s);
                        var list = new NbtList { ElementType = elementType };
                        for (int i = 0; i < count; i++)
                            list.Items.Add(ReadPayload(s, elementType));
                        return list;
                    }

                case NbtType.Compound:
                    {
                        var compound = new NbtCompound();
                        while (true)
                        {
                            var childType = (NbtType)(sbyte)s.ReadByte();
                            if (childType == NbtType.End) break;
                            var name = ReadName(s);
                            compound.Tags[name] = ReadPayload(s, childType);
                        }
                        return compound;
                    }

                case NbtType.IntArray:
                    {
                        var count = ReadInt32(s);
                        var arr = new int[count];
                        for (int i = 0; i < count; i++) arr[i] = ReadInt32(s);
                        return new NbtIntArray(arr);
                    }

                case NbtType.LongArray:
                    {
                        var count = ReadInt32(s);
                        var arr = new long[count];
                        for (int i = 0; i < count; i++) arr[i] = ReadInt64(s);
                        return new NbtLongArray(arr);
                    }

                default:
                    throw new InvalidDataException("未知 NBT 标签类型: " + type);
            }
        }

        private static void WritePayload(Stream s, NbtTag tag)
        {
            switch (tag.Type)
            {
                case NbtType.Byte:
                    s.WriteByte((byte)((NbtByte)tag).Value);
                    break;

                case NbtType.Short:
                    WriteUInt16(s, (ushort)((NbtShort)tag).Value);
                    break;

                case NbtType.Int:
                    WriteInt32(s, ((NbtInt)tag).Value);
                    break;

                case NbtType.Long:
                    WriteInt64(s, ((NbtLong)tag).Value);
                    break;

                case NbtType.Float:
                    WriteBytes(s, BitConverter.GetBytes(((NbtFloat)tag).Value));
                    break;

                case NbtType.Double:
                    WriteBytes(s, BitConverter.GetBytes(((NbtDouble)tag).Value));
                    break;

                case NbtType.ByteArray:
                    {
                        var data = ((NbtByteArray)tag).Value;
                        WriteInt32(s, data.Length);
                        WriteBytes(s, data);
                        break;
                    }

                case NbtType.String:
                    {
                        var bytes = new UTF8Encoding(false).GetBytes(((NbtString)tag).Value ?? "");
                        WriteUInt16(s, (ushort)bytes.Length);
                        WriteBytes(s, bytes);
                        break;
                    }

                case NbtType.List:
                    {
                        var list = (NbtList)tag;
                        var elementType = list.Items.Count == 0 ? list.ElementType : list.Items[0].Type;
                        s.WriteByte((byte)elementType);
                        WriteInt32(s, list.Items.Count);
                        foreach (var item in list.Items) WritePayload(s, item);
                        break;
                    }

                case NbtType.Compound:
                    {
                        foreach (var kv in ((NbtCompound)tag).Tags)
                        {
                            s.WriteByte((byte)kv.Value.Type);
                            WriteName(s, kv.Key);
                            WritePayload(s, kv.Value);
                        }
                        s.WriteByte((byte)NbtType.End);
                        break;
                    }

                case NbtType.IntArray:
                    {
                        var arr = ((NbtIntArray)tag).Value;
                        WriteInt32(s, arr.Length);
                        foreach (var v in arr) WriteInt32(s, v);
                        break;
                    }

                case NbtType.LongArray:
                    {
                        var arr = ((NbtLongArray)tag).Value;
                        WriteInt32(s, arr.Length);
                        foreach (var v in arr) WriteInt64(s, v);
                        break;
                    }

                default:
                    throw new InvalidDataException("无法写入 NBT 标签类型: " + tag.Type);
            }
        }

        private static byte[] ReadBytes(Stream s, int count)
        {
            if (count < 0) throw new InvalidDataException("NBT 长度非法: " + count);
            var buffer = new byte[count];
            var read = 0;
            while (read < count)
            {
                var n = s.Read(buffer, read, count - read);
                if (n <= 0) throw new EndOfStreamException("NBT 数据提前结束");
                read += n;
            }
            return buffer;
        }

        private static void WriteBytes(Stream s, byte[] data)
        {
            s.Write(data, 0, data.Length);
        }

        private static ushort ReadUInt16(Stream s)
        {
            var bytes = ReadBytes(s, 2);
            return (ushort)((bytes[0] << 8) | bytes[1]);
        }

        private static void WriteUInt16(Stream s, ushort value)
        {
            s.WriteByte((byte)((value >> 8) & 0xFF));
            s.WriteByte((byte)(value & 0xFF));
        }

        private static int ReadInt32(Stream s)
        {
            var bytes = ReadBytes(s, 4);
            return (bytes[0] << 24) | (bytes[1] << 16) | (bytes[2] << 8) | bytes[3];
        }

        private static void WriteInt32(Stream s, int value)
        {
            s.WriteByte((byte)((value >> 24) & 0xFF));
            s.WriteByte((byte)((value >> 16) & 0xFF));
            s.WriteByte((byte)((value >> 8) & 0xFF));
            s.WriteByte((byte)(value & 0xFF));
        }

        private static long ReadInt64(Stream s)
        {
            var bytes = ReadBytes(s, 8);
            long hi = (long)ReadInt32From(bytes, 0);
            long lo = (uint)ReadInt32From(bytes, 4);
            return (hi << 32) | lo;
        }

        private static int ReadInt32From(byte[] bytes, int offset)
        {
            return (bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];
        }

        private static void WriteInt64(Stream s, long value)
        {
            WriteInt32(s, (int)(value >> 32));
            WriteInt32(s, (int)(value & 0xFFFFFFFF));
        }
    }
}