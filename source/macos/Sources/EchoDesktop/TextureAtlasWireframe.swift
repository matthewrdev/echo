import EchoAtlas
import EchoRendering

typealias TextureAtlasWireframe = EchoAtlas.TextureAtlasWireframe

extension Surface: AtlasGeometry {
    package var vertexCount: Int { vertices.count }
}
