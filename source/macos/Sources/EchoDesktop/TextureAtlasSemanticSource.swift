/// A presentation owns one immutable artifact's overlay. It is computed only on
/// request and released with the presentation, so stale runs cannot share labels.
actor TextureAtlasSemanticSource {
    private var read: (() throws -> TextureAtlasSemantics?)?
    private var loaded = false
    private var value: TextureAtlasSemantics?

    init(read: @escaping () throws -> TextureAtlasSemantics?) {
        self.read = read
    }

    func load() throws -> TextureAtlasSemantics? {
        try Task.checkCancellation()
        if !loaded {
            let result = try read?()
            try Task.checkCancellation()
            value = result
            loaded = true
            read = nil
        }
        return value
    }
}
