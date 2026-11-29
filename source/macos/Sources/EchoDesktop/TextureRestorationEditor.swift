import SwiftUI

struct TextureRestorationEditor: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @ObservedObject var model: TextureRestorationEditorModel
    let data: CameraInspectionData?
    @State private var preview: NSImage?

    private var isSaved: Bool {
        workspace.inspection?.project.settings.textureRestoration == model.savedValue
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            if model.incompatible {
                Text("Different alignment. Clear strokes to paint this run.")
                    .font(.caption).foregroundStyle(.orange)
            }
            Picker(selection: $model.sourceImageId) {
                Text("Choose photo…").tag("")
                ForEach(data?.cameraOrder ?? [], id: \.self) { id in
                    Text(data?.photos[id]?.name ?? id).tag(id)
                }
            } label: {
                EmptyView()
            }
            .accessibilityLabel("Restoration source photo")
            if let preview {
                Image(nsImage: preview).resizable().scaledToFit().frame(maxWidth: .infinity)
                    .accessibilityLabel("Restoration source photograph")
            }
            Picker(selection: $model.paintingEnabled) {
                Text("Paint").tag(true)
                Text("Navigate").tag(false)
            } label: {
                EmptyView()
            }
            .pickerStyle(.segmented).accessibilityLabel("Brush interaction")
            HStack {
                Text("Strength")
                Spacer()
                Text("\(Int((model.strength * 100).rounded()))%").monospacedDigit().foregroundStyle(.secondary)
            }.font(.caption)
            Slider(value: $model.strength, in: 0.05...1).accessibilityLabel("Restoration strength")
            HStack {
                Text("Radius")
                Spacer()
                Text("\(Int(model.radius.rounded())) px").monospacedDigit().foregroundStyle(.secondary)
            }.font(.caption)
            Slider(value: $model.radius, in: 8...120).accessibilityLabel("Restoration brush radius")
            Toggle("Show mask", isOn: $model.showMask)
                .help("Highlight painted surface regions")
            HStack {
                Button("Undo", systemImage: "arrow.uturn.backward", action: model.undo)
                    .disabled(model.undoHistory.isEmpty).help("Undo stroke")
                Button("Redo", systemImage: "arrow.uturn.forward", action: model.redo)
                    .disabled(model.redoHistory.isEmpty).help("Redo stroke")
                Button("Clear", systemImage: "eraser", action: model.clear)
                    .disabled(model.painting.strokes.isEmpty && !model.incompatible).help("Clear all strokes")
                Spacer()
                if !model.painting.strokes.isEmpty {
                    Text("\(model.painting.strokes.count) strokes").font(.caption).foregroundStyle(.secondary)
                }
            }.labelStyle(.iconOnly)
            Divider()
            HStack {
                Button(workspace.busy ? "Saving…" : "Save") {
                    guard var settings = workspace.inspection?.project.settings else { return }
                    settings.textureRestoration = model.savedValue
                    workspace.save(settings: settings)
                }
                .buttonStyle(.borderedProminent)
                .disabled(!workspace.canEdit || model.incompatible || !model.painting.isValid || isSaved)
                if !isSaved {
                    Text("Unsaved").font(.caption).foregroundStyle(.secondary)
                } else if model.savedValue != nil {
                    Label("Saved", systemImage: "checkmark.circle").font(.caption).foregroundStyle(.green)
                }
            }
            Text("Reprocess Texture to apply.").font(.caption).foregroundStyle(.secondary)
        }
        .task(id: model.sourceImageId) {
            preview = nil
            guard let data, let photo = data.photos[model.sourceImageId] else { return }
            let file = data.root.appendingPathComponent(photo.preview.isEmpty ? photo.source : photo.preview)
            let image = await Task.detached(priority: .userInitiated) { NSImage(contentsOf: file) }.value
            guard !Task.isCancelled else { return }
            preview = image
        }
    }

}
