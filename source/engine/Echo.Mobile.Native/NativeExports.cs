using System.Runtime.InteropServices;
using System.Text.Json;
using Echo.Mobile;

namespace Echo.Mobile.Native;

// Stateless C ABI boundary. All mutable state belongs to the caller's opaque job handle.
public static unsafe class NativeExports
{
    [UnmanagedCallersOnly(EntryPoint = "echo_mobile_version")]
    public static int Version() => 1;

    [UnmanagedCallersOnly(EntryPoint = "echo_mobile_create")]
    public static nint Create(byte* json, int length)
    {
        if (json == null || length is < 1 or > 262144)
        {
            return 0;
        }

        try
        {
            var request = JsonSerializer.Deserialize(new ReadOnlySpan<byte>(json, length), MobileJsonContext.Default.MobileAlignmentRequest);
            if (request == null)
            {
                return 0;
            }

            var job = new MobileEngineComposition().Create(request);
            var handle = GCHandle.Alloc(job);
            try
            {
                job.Start();
            }
            catch
            {
                job.Dispose();
                handle.Free();
                throw;
            }
            return GCHandle.ToIntPtr(handle);
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "echo_mobile_status")]
    public static int Status(nint handle, byte* destination, int capacity)
    {
        if (handle == 0 || capacity < 0)
        {
            return -1;
        }

        try
        {
            var job = (MobileProcessingJob)GCHandle.FromIntPtr(handle).Target!;
            var bytes = JsonSerializer.SerializeToUtf8Bytes(job.Status(), MobileJsonContext.Default.MobileJobStatus);
            if (destination != null && capacity >= bytes.Length)
            {
                bytes.CopyTo(new Span<byte>(destination, capacity));
            }

            return bytes.Length;
        }
        catch
        {
            return -1;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "echo_mobile_pause")]
    public static int Pause(nint handle, int paused)
    {
        if (handle == 0)
        {
            return -1;
        }
        try
        {
            ((MobileProcessingJob)GCHandle.FromIntPtr(handle).Target!).Pause(paused != 0);
            return 0;
        }
        catch
        {
            return -1;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "echo_mobile_set_duty")]
    public static int SetDuty(nint handle, int percent)
    {
        if (handle == 0 || percent is < 0 or > 100)
        {
            return -1;
        }

        try
        {
            ((MobileProcessingJob)GCHandle.FromIntPtr(handle).Target!).SetDuty(percent);
            return 0;
        }
        catch
        {
            return -1;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "echo_mobile_cancel")]
    public static int Cancel(nint handle)
    {
        if (handle == 0)
        {
            return -1;
        }

        try
        {
            ((MobileProcessingJob)GCHandle.FromIntPtr(handle).Target!).Cancel();
            return 0;
        }
        catch
        {
            return -1;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "echo_mobile_release")]
    public static int Release(nint handle)
    {
        if (handle == 0)
        {
            return -1;
        }

        try
        {
            var reference = GCHandle.FromIntPtr(handle);
            var job = (MobileProcessingJob)reference.Target!;
            if (!job.IsFinished)
            {
                return 1;
            }

            job.Dispose();
            reference.Free();
            return 0;
        }
        catch
        {
            return -1;
        }
    }
}
