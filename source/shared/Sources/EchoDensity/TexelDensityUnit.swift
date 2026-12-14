public enum TexelDensityUnit: String, CaseIterable, Sendable {
    case metre = "texels/m"
    case centimetre = "texels/cm"
    case squareCentimetre = "texels/cm²"

    public func convert(_ perMetre: Double) -> Double {
        switch self {
        case .metre: return perMetre
        case .centimetre: return perMetre / 100
        case .squareCentimetre: return perMetre * perMetre / 10_000
        }
    }
}
