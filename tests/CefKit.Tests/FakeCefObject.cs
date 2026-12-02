using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using CefKit.Interop;

namespace CefKit.Tests;

/// <summary>
/// A native object as CEF would pass or return one, for tests without libcef: a zeroed CEF struct with the reference
/// counting functions of its base, which count the calls per object. A test sets the functions it needs.
/// </summary>
internal sealed unsafe class FakeCefObject<T> : IDisposable
    where T : unmanaged
{
    public FakeCefObject()
    {
        Ptr = (T*)NativeMemory.AllocZeroed((nuint)sizeof(T));
        var b = (cef_base_ref_counted_t*)Ptr;
        b->size = (nuint)sizeof(T);
        b->add_ref = &FakeRefCounts.AddRef;
        b->release = &FakeRefCounts.Release;
        b->has_one_ref = &FakeRefCounts.HasOneRef;
        b->has_at_least_one_ref = &FakeRefCounts.HasAtLeastOneRef;
    }

    public T* Ptr { get; }

    /// <summary>
    /// References taken by the code under test.
    /// </summary>
    public int AddRefs => FakeRefCounts.AddRefs.GetValueOrDefault((nint)Ptr);

    /// <summary>
    /// References released by the code under test.
    /// </summary>
    public int Releases => FakeRefCounts.Releases.GetValueOrDefault((nint)Ptr);

    public void Dispose()
    {
        FakeRefCounts.Forget((nint)Ptr);
        NativeMemory.Free(Ptr);
    }
}

/// <summary>
/// Reference counting calls of the fake objects, by object address.
/// </summary>
internal static unsafe class FakeRefCounts
{
    public static readonly ConcurrentDictionary<nint, int> AddRefs = new();

    public static readonly ConcurrentDictionary<nint, int> Releases = new();

    public static void Forget(nint ptr)
    {
        AddRefs.TryRemove(ptr, out _);
        Releases.TryRemove(ptr, out _);
    }

    [UnmanagedCallersOnly]
    public static void AddRef(cef_base_ref_counted_t* self) => AddRefs.AddOrUpdate((nint)self, 1, static (_, n) => n + 1);

    [UnmanagedCallersOnly]
    public static int Release(cef_base_ref_counted_t* self)
    {
        Releases.AddOrUpdate((nint)self, 1, static (_, n) => n + 1);
        return 0;
    }

    [UnmanagedCallersOnly]
    public static int HasOneRef(cef_base_ref_counted_t* self) => 0;

    [UnmanagedCallersOnly]
    public static int HasAtLeastOneRef(cef_base_ref_counted_t* self) => 1;
}
