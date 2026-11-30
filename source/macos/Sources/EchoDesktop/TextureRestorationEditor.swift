import SwiftUI

struct TextureRestorationEditor: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @ObservedObject var model: TextureRestorationEditorModel
    let data: CameraInspectionData?
    var surfaceAvailable = true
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
            if !surfaceAvailable {
                Text("Open Mesh or Texture to restore photos. A surface is required to check camera coverage.")
                    .font(.caption).foregroundStyle(.secondary)
            }
            HStack {
                Button("Previous camera", systemImage: "chevron.left") { model.moveCamera(by: -1) }
                    .disabled(model.strokeActive || (model.cameraIndex ?? 0) == 0)
                    .keyboardShortcut(.leftArrow, modifiers: [])
                Spacer()
                if let index = model.cameraIndex {
                    Text("Camera \(index + 1) of \(model.visibleCameraIDs.count)")
                        .font(.caption).monospacedDigit()
                } else {
                    Text("No camera sees this area").font(.caption).foregroundStyle(.secondary)
                }
                Spacer()
                Button("Next camera", systemImage: "chevron.right") { model.moveCamera(by: 1) }
                    .disabled(model.strokeActive || (model.cameraIndex ?? -1) >= model.visibleCameraIDs.count - 1)
                    .keyboardShortcut(.rightArrow, modifiers: [])
            }
            .labelStyle(.iconOnly)
            if let photo = data?.photos[model.sourceImageId] {
                Text(photo.name).font(.caption).lineLimit(1).help(photo.name)
            }
            Text("Point at the surface to choose a source. Use ← / → to compare cameras that see that area.")
                .font(.caption).foregroundStyle(.secondary)
            Text("Paint is limited to the selected camera’s visible coverage.")
                .font(.caption).foregroundStyle(.secondary)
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
