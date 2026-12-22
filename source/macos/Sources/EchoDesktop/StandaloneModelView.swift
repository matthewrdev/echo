import EchoAtlas
import EchoRendering
import SwiftUI

struct StandaloneModelView: View {
    let url: URL
    let reader: StandaloneModelReading
    @StateObject private var controller = SceneViewportController()
    @State private var showGround = false
    @State private var document: StandaloneModelDocument?
    @State private var tab = StandaloneModelTab.mesh
    @State private var meshMode = MeshViewMode.textured
    @State private var displayed: ArtifactPresentation?
    @State private var atlasMode = TextureAtlasViewMode.uvs
    @State private var atlas: TextureAtlasPresentation?
    @State private var atlasError: String?
    @State private var changingMode = false
    @State private var error: String?

    var body: some View {
        Group {
            if let document {
                content(document)
            } else if let error {
                ContentUnavailableView {
                    Label("Couldn’t open GLB", systemImage: "exclamationmark.triangle")
                } description: {
                    Text(error).textSelection(.enabled)
                }
            } else {
                ProgressView("Opening \(url.lastPathComponent)…")
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .task(id: url) {
            do {
                let loaded = try await reader.open(url)
                try Task.checkCancellation()
                document = loaded
                displayed = loaded.presentation
                if loaded.presentation == nil { tab = .info }
            } catch is CancellationError {
                return
            } catch {
                self.error = error.localizedDescription
            }
        }
    }

    private func content(_ document: StandaloneModelDocument) -> some View {
        VStack(spacing: 10) {
            HStack {
                Picker("View", selection: $tab) {
                    ForEach(StandaloneModelTab.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                }.pickerStyle(.segmented).frame(width: 270).accessibilityIdentifier("glb.view")
                Spacer()
                if tab == .mesh, document.asset != nil {
                    if changingMode { ProgressView().controlSize(.small) }
                    Picker("Display", selection: $meshMode) {
                        ForEach(MeshViewMode.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                    }.frame(width: 210).accessibilityIdentifier("glb.meshMode")
                }
            }
            if let notice = document.information.previewNotice, tab != .info {
                Text(notice).font(.caption).foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            ZStack {
                if let presentation = displayed {
                    Artifact3DViewer(
                        presentation: presentation, openFeatures: { _ in },
                        controller: controller,
                        showGround: $showGround
                    )
                    .overlay(alignment: .bottomLeading) {
                        if presentation.meshMode == .normals {
                            Text("Face normals · RGB = (XYZ + 1) / 2 · local coordinates")
                                .font(.caption).padding(8).background(.regularMaterial).padding(10)
                        }
                    }
                    .opacity(tab == .mesh ? 1 : 0)
                    .allowsHitTesting(tab == .mesh).accessibilityHidden(tab != .mesh)
                }
                if tab == .info {
                    GlbInformationView(information: document.information)
                } else if tab == .texture, let asset = document.asset {
                    texture(asset)
                } else if document.presentation == nil {
                    ContentUnavailableView {
                        Label("Preview unavailable", systemImage: "cube.transparent")
                    } description: {
                        Text(document.previewError ?? "This GLB mesh profile is not supported.")
                        Text("The Info tab contains the file’s model information.")
                    }
                }
            }
        }
        .padding(12)
        .task(id: meshMode) {
            guard let asset = document.asset, var presentation = document.presentation,
                let scene = presentation.scene
            else { return }
            changingMode = true
            defer { changingMode = false }
            do {
                let preview = try await StandaloneModelPreview(asset, mode: meshMode, density: presentation.density)
                try Task.checkCancellation()
                for material in preview.geometry.materials {
                    material.isDoubleSided = controller.view?.showBackFaces ?? true
                }
                scene.rootNode.childNode(withName: "artifact", recursively: false)?.geometry = preview.geometry
                presentation.meshMode = meshMode
                presentation.holes = preview.holes
                displayed = presentation
            } catch {}
        }
    }

    private func texture(_ asset: GlbAsset) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            if let image = asset.image.cgImage(forProposedRect: nil, context: nil, hints: nil) {
                Text("Base colour texture · \(image.width) × \(image.height) px · TEXCOORD_0")
                    .font(.headline)
            }
            Text(
                "Coverage is the unique UV footprint inside 0–1. Wrapping outside this tile is clipped; padding cannot be inferred from a GLB."
            )
            .font(.caption).foregroundStyle(.secondary)
            if let atlas {
                if let image = asset.image.cgImage(forProposedRect: nil, context: nil, hints: nil),
                    max(image.width, image.height) > 2048
                {
                    Text(
                        "Coverage estimated at \(atlas.coverage.statistics.width) × \(atlas.coverage.statistics.height) samples. Atlas image retains its original resolution."
                    )
                    .font(.caption).foregroundStyle(.secondary)
                }
                TextureAtlasViewport(data: atlas, mode: $atlasMode)
            } else if let atlasError {
                ContentUnavailableView(
                    "Texture preview unavailable", systemImage: "photo", description: Text(atlasError))
            } else {
                ProgressView("Mapping UV coverage…").frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
        .task {
            guard atlas == nil else { return }
            do {
                let loaded = try await StandaloneModelPreview.atlas(asset)
                try Task.checkCancellation()
                atlas = loaded
            } catch is CancellationError {
                return
            } catch {
                atlasError = error.localizedDescription
            }
        }
    }
}
