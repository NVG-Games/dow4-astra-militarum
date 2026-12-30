using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace AstraMilitarum.Import
{
    /// <summary>
    /// Reads the archives of the older Dawn of War games (".sga"): version 2 is Dawn of War, versions 4 and 5 are Dawn of War II.
    /// <code>
    /// "_ARCHIVE" u16 major u16 minor md5[16] wchar name[64] md5[16]
    /// v2:   u32 tocSize u32 dataOffset;                              table of contents at 180
    /// v4/5: u32 tocSize u32 dataOffset u32 tocOffset u32 platform;   table of contents at tocOffset
    /// table of contents: (u32 offset, u16 count) for sections, folders, files, names, relative to its start
    /// folder 12 bytes: u32 name, u16 firstSub, lastSub, firstFile, lastFile
    /// file v2 20 bytes: u32 name, flags, offset, packed, size;   v4/5 22 bytes: u32 name, offset, packed, size, time, u16 flags
    /// </code>
    /// A file whose packed size differs from its size is a zlib stream. Only the table of contents stays in memory.
    /// </summary>
    internal sealed class SgaArchive : IDisposable
    {
        private readonly struct Entry
        {
            public readonly long Offset;
            public readonly int Packed, Size;
            public Entry(long offset, int packed, int size) { Offset = offset; Packed = packed; Size = size; }
        }

        private const int MaxFile = 256 << 20;   // nothing we read comes near this; stops a corrupt size
        private readonly FileStream _stream;
        private readonly Dictionary<string, Entry> _files = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        public string Path { get; }

        public SgaArchive(string path)
        {
            Path = path;
            _stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            try { ReadContents(); }
            catch (Exception e)
            {
                _stream.Dispose();
                if (e is ArgumentException || e is IndexOutOfRangeException || e is OverflowException) throw new InvalidDataException($"{path}: bad table of contents", e);
                throw;
            }
        }

        private void ReadContents()
        {
            byte[] head = Read(0, 200);
            if (Encoding.ASCII.GetString(head, 0, 8) != "_ARCHIVE") throw new InvalidDataException($"{Path} is not an SGA archive");
            int version = BitConverter.ToUInt16(head, 8);
            if (version != 2 && version != 4 && version != 5) throw new InvalidDataException($"{Path}: SGA version {version} is not supported");
            long size = BitConverter.ToUInt32(head, 172), data = BitConverter.ToUInt32(head, 176), toc = version == 2 ? 180 : BitConverter.ToUInt32(head, 180);
            if (size < 24 || size > MaxFile || toc + size > _stream.Length) throw new InvalidDataException($"{Path}: bad table of contents");
            byte[] b = Read(toc, (int)size);
            int folderAt = (int)BitConverter.ToUInt32(b, 6), folders = BitConverter.ToUInt16(b, 10);
            int fileAt = (int)BitConverter.ToUInt32(b, 12), files = BitConverter.ToUInt16(b, 16), nameAt = (int)BitConverter.ToUInt32(b, 18);

            string Name(uint offset)
            {
                int start = checked(nameAt + (int)offset), stop = start;
                while (b[stop] != 0) stop++;
                return Encoding.Latin1.GetString(b, start, stop - start);
            }

            int step = version == 2 ? 20 : 22, first = version == 2 ? 8 : 4;   // v2 has its flags before the offset
            for (int i = 0; i < folders; i++)
            {
                int o = folderAt + 12 * i;
                string folder = Name(BitConverter.ToUInt32(b, o)).Replace('\\', '/').Trim('/');
                int last = Math.Min((int)BitConverter.ToUInt16(b, o + 10), files);
                for (int f = BitConverter.ToUInt16(b, o + 8); f < last; f++)
                {
                    int e = fileAt + step * f;
                    string name = Name(BitConverter.ToUInt32(b, e));
                    _files[folder.Length == 0 ? name : folder + "/" + name] = new Entry(data + BitConverter.ToUInt32(b, e + first),
                        (int)BitConverter.ToUInt32(b, e + first + 4), (int)BitConverter.ToUInt32(b, e + first + 8));
                }
            }
        }

        private byte[] Read(long offset, int count)
        {
            _stream.Position = offset;
            var b = new byte[count];
            for (int at = 0; at < count;)
            {
                int n = _stream.Read(b, at, count - at);
                if (n <= 0) throw new EndOfStreamException($"{Path} ends inside a file");
                at += n;
            }
            return b;
        }

        public bool Contains(string path) => _files.ContainsKey(path);

        public byte[] ReadFile(string path)
        {
            var e = _files[path];
            if (e.Packed < 0 || e.Packed > MaxFile || e.Size < 0 || e.Size > MaxFile) throw new InvalidDataException($"{Path}: {path} has a bad size");
            byte[] raw = Read(e.Offset, e.Packed);
            if (e.Packed == e.Size) return raw;
            using var z = new ZLibStream(new MemoryStream(raw), CompressionMode.Decompress);
            var data = new byte[e.Size];
            for (int at = 0; at < data.Length;)
            {
                int n = z.Read(data, at, data.Length - at);
                if (n <= 0) throw new EndOfStreamException($"{Path}: {path} is cut short");
                at += n;
            }
            return data;
        }

        public void Dispose() => _stream.Dispose();
    }

    /// <summary>The files of one old game: its archives, the last one that has a file wins (that is how the games patch themselves).</summary>
    internal sealed class ArtSource : IDisposable
    {
        private readonly List<SgaArchive> _archives = new List<SgaArchive>();

        public int Archives => _archives.Count;

        /// <summary>Later archives override earlier ones. A missing or unreadable archive is skipped with a note.</summary>
        public void Add(string archive, Action<string> log)
        {
            if (!File.Exists(archive)) return;
            try { _archives.Add(new SgaArchive(archive)); }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException) { log($"skipped {archive}: {e.Message}"); }
        }

        public byte[] TryRead(string path)
        {
            for (int i = _archives.Count - 1; i >= 0; i--)
                if (_archives[i].Contains(path)) return _archives[i].ReadFile(path);
            return null;
        }

        public byte[] Read(string path) => TryRead(path) ?? throw new FileNotFoundException($"{path} is not in the game's archives");

        public void Dispose() { foreach (var a in _archives) a.Dispose(); }
    }

    /// <summary>A node of a "Relic Chunky" file: FOLD chunks hold chunks, DATA chunks hold bytes. Models and textures of both games use it.</summary>
    internal sealed class Chunk
    {
        public string Tag = "", Name = "";
        public byte[] Data;
        public readonly List<Chunk> Children = new List<Chunk>();

        public static Chunk Parse(byte[] b)
        {
            if (b.Length < 24 || Encoding.ASCII.GetString(b, 0, 12) != "Relic Chunky") throw new InvalidDataException("not a Relic Chunky file");
            bool v3 = BitConverter.ToUInt32(b, 16) == 3;   // version 3 has a longer file header and 8 more bytes per chunk
            var root = new Chunk();
            ReadLevel(b, v3 ? (int)BitConverter.ToUInt32(b, 24) : 24, b.Length, v3 ? 28 : 20, root, 0);
            return root;
        }

        private static void ReadLevel(byte[] b, int at, int end, int header, Chunk parent, int depth)
        {
            if (depth > 64) throw new InvalidDataException("chunks are nested too deep");
            while (at + 20 <= end)
            {
                string tag = Encoding.Latin1.GetString(b, at, 8);
                bool folder = tag.StartsWith("FOLD", StringComparison.Ordinal);
                if (!folder && !tag.StartsWith("DATA", StringComparison.Ordinal)) break;
                long size = BitConverter.ToUInt32(b, at + 12), nameLength = BitConverter.ToUInt32(b, at + 16);
                long body = at + header + nameLength;
                if (body + size > end) throw new InvalidDataException($"chunk {tag} runs past its parent");
                var c = new Chunk { Tag = tag, Name = Encoding.Latin1.GetString(b, at + header, (int)nameLength).TrimEnd('\0') };
                if (folder) ReadLevel(b, (int)body, (int)(body + size), header, c, depth + 1);
                else c.Data = b.AsSpan((int)body, (int)size).ToArray();
                parent.Children.Add(c);
                at = (int)(body + size);
            }
        }

        /// <summary>First chunk at a path like "FOLDTXTR/FOLDIMAG/DATAATTR", or null.</summary>
        public Chunk Find(string path)
        {
            int cut = path.IndexOf('/');
            string head = cut < 0 ? path : path.Substring(0, cut);
            foreach (var c in Children)
            {
                if (c.Tag != head) continue;
                var hit = cut < 0 ? c : c.Find(path.Substring(cut + 1));
                if (hit != null) return hit;
            }
            return null;
        }

        /// <summary>Every chunk with this tag, at any depth, in file order.</summary>
        public List<Chunk> All(string tag)
        {
            var hits = new List<Chunk>();
            Collect(tag, hits);
            return hits;
        }

        private void Collect(string tag, List<Chunk> hits)
        {
            foreach (var c in Children)
            {
                if (c.Tag == tag) hits.Add(c);
                c.Collect(tag, hits);
            }
        }
    }

    /// <summary>Little-endian reader over a chunk's bytes. Reading past the end throws.</summary>
    internal sealed class ByteReader
    {
        private readonly byte[] _b;
        public int At;

        public ByteReader(byte[] b, int at = 0) { _b = b; At = at; }

        public int Left => _b.Length - At;
        public byte U8() => _b[At++];
        public ushort U16() { var v = BitConverter.ToUInt16(_b, At); At += 2; return v; }
        public int I32() { var v = BitConverter.ToInt32(_b, At); At += 4; return v; }
        public float F32() { var v = BitConverter.ToSingle(_b, At); At += 4; return v; }
        public V3 Vec() => new V3(F32(), F32(), F32());

        /// <summary>A count of items of at least <paramref name="bytesEach"/> bytes; rejects one that cannot fit in the rest.</summary>
        public int Count(int bytesEach)
        {
            int n = I32();
            if (n < 0 || (long)n * bytesEach > Left) throw new InvalidDataException($"a count of {n} does not fit in the {Left} bytes left");
            return n;
        }

        public string Str()
        {
            int n = Count(1);
            string s = Encoding.Latin1.GetString(_b, At, n);
            At += n;
            return s;
        }
    }
}
