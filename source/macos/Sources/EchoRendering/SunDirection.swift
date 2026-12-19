import Foundation
import simd

package enum SunDirection {
    // NOAA fractional year approximation. Work in UTC to avoid local daylight-saving discontinuities.
    // https://gml.noaa.gov/grad/solcalc/solareqns.PDF
    package static func vector(at date: Date, origin: GeoPosition) -> SIMD3<Double> {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = .gmt
        let day = calendar.ordinality(of: .day, in: .year, for: date) ?? 1
        let days = calendar.range(of: .day, in: .year, for: date)?.count ?? 365
        let minutes = date.timeIntervalSince(calendar.startOfDay(for: date)) / 60
        let year = 2 * Double.pi * (Double(day - 1) + minutes / 1440 - 0.5) / Double(days)
        let correction =
            229.18
            * (0.000075 + 0.001868 * cos(year) - 0.032077 * sin(year)
                - 0.014615 * cos(2 * year) - 0.040849 * sin(2 * year))
        let declination =
            0.006918 - 0.399912 * cos(year) + 0.070257 * sin(year)
            - 0.006758 * cos(2 * year) + 0.000907 * sin(2 * year) - 0.002697 * cos(3 * year) + 0.00148 * sin(3 * year)
        let hour = ((minutes + correction) / 4 + origin.longitude - 180) * Double.pi / 180
        let latitude = origin.latitude * Double.pi / 180
        let horizontal = cos(declination) * cos(hour)
        return SIMD3(
            -cos(declination) * sin(hour),
            sin(latitude) * sin(declination) + cos(latitude) * horizontal,
            sin(latitude) * horizontal - cos(latitude) * sin(declination))
    }
}
