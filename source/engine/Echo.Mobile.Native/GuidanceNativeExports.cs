using System.Runtime.InteropServices;
using System.Text.Json;
using Echo.Mobile;

namespace Echo.Mobile.Native;

public static unsafe class GuidanceNativeExports
{
    [UnmanagedCallersOnly(EntryPoint = "echo_guidance_create")]
    public static nint Create()
    {
        try
        {
            return GCHandle.ToIntPtr(GCHandle.Alloc(new MobileEngineComposition().CreateGuidance()));
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "echo_guidance_analyze")]
    public static int Analyze(nint handle, byte* gray, int width, int height, int saveReference, byte* destination, int capacity)
    {
        var invalidInput = handle == 0 || gray == null || width is < 32 or > 640 || height is < 32 or > 640;
        var invalidOutput = destination == null || capacity < 8192;
        if (invalidInput || invalidOutput)
        {
            return -1;
        }

        try
        {
            var guidance = (MobileCaptureGuidance)GCHandle.FromIntPtr(handle).Target!;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            var result = guidance.Analyze(new ReadOnlySpan<byte>(gray, width * height), width, height, saveReference != 0, deadline.Token);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(result, MobileJsonContext.Default.MobileGuidanceResult);
            if (bytes.Length > capacity)
            {
                return -1;
            }

            bytes.CopyTo(new Span<byte>(destination, capacity));
            return bytes.Length;
        }
        catch (OperationCanceledException)
        {
            return -2;
        }
        catch
        {
            return -1;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "echo_guidance_release")]
    public static void Release(nint handle)
    {
        if (handle != 0)
        {
            GCHandle.FromIntPtr(handle).Free();
        }
    }
}
