import SwiftUI

struct AttributionView: View {
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Label("Dependencies & Attribution", systemImage: "doc.text.magnifyingglass")
                    .font(.title2.bold())
                Spacer()
            }.padding(20)
            Divider()
            ScrollView {
                VStack(alignment: .leading, spacing: 18) {
                    Group {
                        Text("Optional sky, rock and vegetation detection").font(.headline)
                        Text(
                            "New projects use Optimised sky for depth and texture. Vegetation processing and cliff recovery require the scene model. Existing projects keep their saved classification mode."
                        )
                        Text("Why Hugging Face?").font(.headline)
                        Text(
                            "Echo downloads the required model from Hugging Face on first use. Optimised sky uses a 17.5 MB download. Scene classification uses a 228 MB download. ONNX Runtime processes photos locally. Echo never sends photos to Hugging Face."
                        )
                        Text("What gets cached?").font(.headline)
                        Text(
                            "Echo shares verified models across projects in ~/Library/Caches/Echo/models. Cached models work offline. Changes to the classifier or camera alignment can require new masks."
                        )
                    }
                    Group {
                        Text("Optimised sky").font(.headline)
                        Text(
                            "DeepLab MobileNetV2 sky segmentation, published by vinimuchulski. The model card does not specify a licence for the weights."
                        )
                        Link(
                            "Sky model and training information",
                            destination: URL(
                                string: "https://huggingface.co/vinimuchulski/sky-segmentation-wolosky-net-model")!)
                        DisclosureGroup("Pinned sky model version") {
                            Text("Revision 28b86e918cc6c20317cab5fa3c60596240eda076")
                            Text("SHA-256 7067d47c05616e2b4b0401d68881dfacf1587ba1db6b1dae380d42e883f46558")
                        }.font(.caption)
                    }
                    Group {
                        Text("Scene model attribution").font(.headline)
                        Text(
                            "UPerNet with a ConvNeXt-Tiny backbone, published by OpenMMLab and trained on ADE20K. The downloaded ONNX conversion is published by JElvis using the original fp32 weights. Both repositories declare MIT licensing."
                        )
                        Link(
                            "OpenMMLab source model",
                            destination: URL(string: "https://huggingface.co/openmmlab/upernet-convnext-tiny")!)
                        Link(
                            "JElvis conversion and license",
                            destination: URL(string: "https://huggingface.co/JElvis/upernet-convnext-tiny-ade-onnx")!)
                        DisclosureGroup("Pinned model version") {
                            Text("Revision: a8e2807c3479bc617b37d8ed53e68660b3fa1ebb")
                            Text("SHA-256: fea729ab6c5d338bc79ad3d986b073e6faa12c97255eafd78a1f7145326e534e")
                        }.font(.caption)
                        Text("Commercial-use status").font(.headline)
                        Text(
                            "The declared MIT licenses permit commercial use and redistribution with the required notices. However, ADE20K's original-image terms restrict dataset use to non-commercial research and education. Those terms do not explicitly settle commercial use of pretrained weights. Echo does not distribute the dataset. The weights need licensing review before commercial release; their MIT declaration is not complete commercial clearance."
                        )
                        Link("ADE20K dataset terms", destination: URL(string: "https://ade20k.csail.mit.edu/terms/")!)
                        Link(
                            "Hugging Face service terms",
                            destination: URL(string: "https://huggingface.co/terms-of-service")!)
                    }
                    Group {
                        Text("Local inference dependencies").font(.headline)
                        Text(
                            "Microsoft ONNX Runtime 1.23.2 (MIT), its managed C# bindings 1.23.2 (MIT), and System.Numerics.Tensors 9.0.0 (MIT). ONNX Runtime includes native libraries and additional third-party notices. Python, PyTorch, Transformers and the Hugging Face client are not installed by this feature."
                        )
                        Link(
                            "ONNX Runtime license",
                            destination: URL(string: "https://github.com/microsoft/onnxruntime/blob/v1.23.2/LICENSE")!)
                        Text("Other Echo dependencies").font(.headline)
                        Text(
                            "Echo also uses MetadataExtractor, XmpCore, SkiaSharp, MathNet.Numerics and the bundled PoissonRecon worker. The packaged notices describe these dependencies and include the bundled license texts."
                        )
                        if let resources = Bundle.main.resourceURL,
                            FileManager.default.fileExists(
                                atPath: resources.appendingPathComponent("licenses/README.md").path)
                        {
                            Button("Open all third-party notices") {
                                NSWorkspace.shared.open(resources.appendingPathComponent("licenses/README.md"))
                            }
                            Button("Open bundled license texts") {
                                NSWorkspace.shared.open(resources.appendingPathComponent("licenses", isDirectory: true))
                            }
                        }
                        Text("Licensing sources reviewed 16 November 2026.").font(.caption).foregroundStyle(.secondary)
                    }
                }
                .font(.callout).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading).padding(20)
            }
            Divider()
            HStack {
                Spacer()
                Button("Done") { dismiss() }.keyboardShortcut(.defaultAction)
            }.padding(16)
        }.frame(width: 720, height: 720)
    }
}
