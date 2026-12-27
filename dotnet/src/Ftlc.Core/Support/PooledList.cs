using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Ftlc.Support;

/// <summary>A growable buffer over <see cref="ArrayPool{T}"/>, for temporaries on hot paths. Dispose returns the array.</summary>
public ref struct PooledList<T>
{
    private T[]? _rented;
    private Span<T> _span;
    private int _count;

    /// <summary>Starts in <paramref name="initial"/> (typically <c>stackalloc</c>) and rents only when that is full.</summary>
    public PooledList(Span<T> initial) { _span = initial; _rented = null; _count = 0; }

    public readonly int Count => _count;
    public readonly ref T this[int i] => ref _span[..Math.Max(_count, 0)][i];

    [UnscopedRef]
    public readonly Span<T> Span => _span[.._count];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Add(T v)
    {
        if (_count == _span.Length) Grow(_count + 1);
        _span[_count++] = v;
    }

    public void AddRange(ReadOnlySpan<T> s)
    {
        if (_count + s.Length > _span.Length) Grow(_count + s.Length);
        s.CopyTo(_span[_count..]);
        _count += s.Length;
    }

    public void Clear() => _count = 0;
    public T Pop() => _span[--_count];

    private void Grow(int need)
    {
        T[] a = ArrayPool<T>.Shared.Rent(Math.Max(need, Math.Max(16, _span.Length * 2)));
        _span[.._count].CopyTo(a);
        T[]? old = _rented;
        _span = _rented = a;
        if (old != null) ArrayPool<T>.Shared.Return(old, RuntimeHelpers.IsReferenceOrContainsReferences<T>());
    }

    public void Dispose()
    {
        if (_rented is { } r) ArrayPool<T>.Shared.Return(r, RuntimeHelpers.IsReferenceOrContainsReferences<T>());
        this = default;
    }
}
