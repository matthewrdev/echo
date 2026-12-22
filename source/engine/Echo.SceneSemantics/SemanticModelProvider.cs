
namespace Echo.SceneSemantics;

public sealed class SemanticModelProvider : ISemanticModelProvider
{
    private readonly IModelAssetCache cache;
    private readonly ModelAsset model = new()
    {
        Name = "UPerNet sky, vegetation and rock model",
        FileName = "upernet-convnext-tiny-ade.onnx",
        Fingerprint = "fea729ab6c5d338bc79ad3d986b073e6faa12c97255eafd78a1f7145326e534e",
        DownloadUri = new Uri("https://huggingface.co/JElvis/upernet-convnext-tiny-ade-onnx/resolve/a8e2807c3479bc617b37d8ed53e68660b3fa1ebb/model.onnx"),
        DownloadSize = "228 MB",
        MaximumBytes = 300L * 1024 * 1024
    };

    private readonly ModelAsset sky = new()
    {
        Name = "DeepLab MobileNetV2 sky model",
        FileName = "deeplab-mobilenetv2-sky.onnx",
        Fingerprint = "7067d47c05616e2b4b0401d68881dfacf1587ba1db6b1dae380d42e883f46558",
        DownloadUri = new Uri("https://huggingface.co/vinimuchulski/sky-segmentation-wolosky-net-model/resolve/28b86e918cc6c20317cab5fa3c60596240eda076/weights/Sky_Unet_DeepLab_v1_MobileNetv2_infer.onnx"),
        DownloadSize = "17.5 MB",
        MaximumBytes = 22_000_000
    };

    public SemanticModelProvider(IModelAssetCache cache)
    {
        this.cache = cache;
    }

    private ModelAsset Select(SemanticModelKind kind) => kind == SemanticModelKind.Sky ? sky : model;

    public string FingerprintFor(SemanticModelKind kind) => Select(kind).Fingerprint;

    public string? FindVerified(CancellationToken cancellation, SemanticModelKind kind = SemanticModelKind.Scene) => cache.FindVerified(Select(kind), cancellation);

    public string EnsureAvailable(CancellationToken cancellation, Action<string>? progress = null,
        SemanticModelKind kind = SemanticModelKind.Scene)
    {
        return cache.EnsureAvailable(Select(kind), cancellation, progress);
    }
}
