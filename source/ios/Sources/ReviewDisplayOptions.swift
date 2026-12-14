import EchoDensity
import Foundation

struct ReviewDisplayOptions: Equatable {
    var mode = ReviewModelMode.textured
    var automaticDensity = false
    var densityUnit = TexelDensityUnit.metre
    var modelVisible = true
    var pointsVisible = false
    var camerasVisible = true
    var pointSize = 3.0
    var cameraOpacity = 1.0
}
