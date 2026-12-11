using System.Runtime.InteropServices;
using System.Text.Json;
using Echo.Mobile;

namespace Echo.Mobile.Native;

public static unsafe class PhotoSubsetNativeExports
{
    [UnmanagedCallersOnly(EntryPoint = "echo_photo_subset_plan")]
    public static int Plan(byte* json, int length, byte* destination, int capacity)
    {
        var invalidInput = json == null || length is < 1 or > 1048576;
        var invalidOutput = destination == null || capacity < 1048576;
        if (invalidInput || invalidOutput)
        {
            return -1;
        }

        try
        {
            var request = JsonSerializer.Deserialize(new ReadOnlySpan<byte>(json, length), MobileJsonContext.Default.MobilePhotoSubsetRequest);
            if (request == null)
            {
                return -1;
            }

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var result = new MobileEngineComposition().CreatePhotoSubsetPlanner().Plan(request, deadline.Token);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(result, MobileJsonContext.Default.MobilePhotoSubsetResult);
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
}
