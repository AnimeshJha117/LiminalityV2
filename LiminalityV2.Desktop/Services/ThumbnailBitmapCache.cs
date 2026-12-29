using Avalonia.Media.Imaging;
using System;
using System.Collections.Generic;
using System.Threading;

namespace LiminalityV2.Desktop.Services;

public sealed class ThumbnailBitmapCache
{
    private const long MaxBytes = 30L * 1024 * 1024;
    public static ThumbnailBitmapCache Shared { get; } = new();
    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<Entry> _lru = new();
    private long _bytes;

    public Lease Acquire(string key, Func<Bitmap> create)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var existing))
            {
                existing.Leases++;
                _lru.Remove(existing.Node!);
                existing.Node = _lru.AddFirst(existing);
                return new Lease(this, existing);
            }

            var bitmap = create();
            var bytes = (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height * 4;

            if (bytes > MaxBytes || !MakeRoom(bytes))
                return new Lease(bitmap);

            var entry = new Entry(key, bitmap, bytes) { Leases = 1 };
            entry.Node = _lru.AddFirst(entry);
            _entries.Add(key, entry);
            _bytes += bytes;

            return new Lease(this, entry);
        }
    }

    private bool MakeRoom(long neededBytes)
    {
        while (_bytes + neededBytes > MaxBytes)
        {
            var candidate = _lru.Last;

            while (candidate is not null && candidate.Value.Leases != 0)
                candidate = candidate.Previous;

            if (candidate is null)
                return false;

            var entry = candidate.Value;
            _lru.Remove(candidate);
            _entries.Remove(entry.Key);
            _bytes -= entry.Bytes;
            entry.Bitmap.Dispose();
        }

        return true;
    }

    private void Release(Entry entry)
    {
        lock (_gate)
        {
            if (entry.Leases > 0)
                entry.Leases--;
        }
    }

    internal sealed class Entry(string key, Bitmap bitmap, long bytes)
    {
        public string Key { get; } = key;
        public Bitmap Bitmap { get; } = bitmap;
        public long Bytes { get; } = bytes;
        public int Leases { get; set; }
        public LinkedListNode<Entry>? Node { get; set; }
    }

    public sealed class Lease : IDisposable
    {
        private ThumbnailBitmapCache? _owner;
        private Entry? _entry;
        private Bitmap? _standalone;

        internal Lease(ThumbnailBitmapCache owner, Entry entry)
        {
            _owner = owner;
            _entry = entry;
        }

        internal Lease(Bitmap standalone) => _standalone = standalone;

        public Bitmap Bitmap =>
            _entry?.Bitmap ?? _standalone ??
            throw new ObjectDisposedException(nameof(Lease));

        public void Dispose()
        {
            var owner = Interlocked.Exchange(ref _owner, null);
            var entry = Interlocked.Exchange(ref _entry, null);

            if (owner is not null && entry is not null)
                owner.Release(entry);

            Interlocked.Exchange(ref _standalone, null)?.Dispose();
        }
    }
}