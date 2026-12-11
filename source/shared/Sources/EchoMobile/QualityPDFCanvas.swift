import CoreGraphics
import CoreText
import Foundation

final class QualityPDFCanvas {
    let context: CGContext
    private let project: String
    private var page = 0
    private var y = 0.0
    private let width = 595.0
    private let height = 842.0

    init(context: CGContext, project: String) {
        self.context = context
        self.project = project
    }

    func newPage() {
        if page > 0 {
            context.restoreGState()
            context.endPDFPage()
        }
        context.beginPDFPage(nil)
        context.saveGState()
        context.setAlpha(1)
        context.setBlendMode(.normal)
        page += 1
        context.setFillColor(CGColor(gray: 1, alpha: 1))
        context.fill(CGRect(x: 0, y: 0, width: width, height: height))
        context.setFillColor(CGColor(red: 0.08, green: 0.2, blue: 0.3, alpha: 1))
        context.fill(CGRect(x: 0, y: height - 72, width: width, height: 72))
        _ = text("ECHO / QUALITY REPORT", x: 36, top: 23, width: 520, size: 18, bold: true, white: true)
        _ = text(String(project.prefix(90)), x: 36, top: 48, width: 520, size: 9, white: true)
        _ = text("Echo · saved-run analysis", x: 36, top: 813, width: 400, size: 8)
        _ = text("\(page)", x: 530, top: 813, width: 30, size: 8)
        y = 91
    }

    func finish() {
        if page > 0 {
            context.restoreGState()
            context.endPDFPage()
        }
        context.closePDF()
    }

    func prepare(_ section: QualityReportSection) {
        let rows = section.rows.reduce(0.0) { total, row in
            total
                + max(
                    24,
                    max(measure(row.label, width: 166, size: 10, bold: true), measure(row.value, width: 335, size: 10))
                        + 12)
        }
        ensure(min(690, rows + measure(section.note, width: 523, size: 9) + 68))
    }

    func heading(_ title: String) {
        ensure(65)
        y += 8
        y += text(title, x: 36, top: y, width: 523, size: 14, bold: true) + 10
    }

    func note(_ value: String) {
        let h = measure(value, width: 523, size: 9)
        ensure(h + 14)
        y += text(value, x: 36, top: y, width: 523, size: 9) + 14
    }

    func row(_ label: String, _ value: String) {
        let value = value.count > 2000 ? String(value.prefix(2000)) + " [truncated]" : value
        let h = max(
            24, max(measure(label, width: 166, size: 10, bold: true), measure(value, width: 335, size: 10)) + 12)
        ensure(h)
        context.setFillColor(CGColor(gray: 0.95, alpha: 1))
        context.fill(CGRect(x: 36, y: height - y - h, width: 523, height: h - 1))
        _ = text(label, x: 43, top: y + 6, width: 166, size: 10, bold: true)
        _ = text(value, x: 217, top: y + 6, width: 335, size: 10)
        y += h
    }

    func diagram(_ review: DesktopReview) {
        ensure(300)
        let rect = CGRect(x: 36, y: height - y - 280, width: 523, height: 280)
        context.saveGState()
        context.setFillColor(CGColor(gray: 0.97, alpha: 1))
        context.fill(rect)
        context.translateBy(x: rect.minX, y: rect.maxY)
        context.scaleBy(x: 1, y: -1)
        let layout = QualityDiagramLayout(review: review, size: rect.size)
        context.setFillColor(CGColor(gray: 0.5, alpha: 0.35))
        for point in layout.points { context.fillEllipse(in: CGRect(x: point.x, y: point.y, width: 1.5, height: 1.5)) }
        context.setStrokeColor(CGColor(red: 0.1, green: 0.4, blue: 0.75, alpha: 0.25))
        context.setLineWidth(0.5)
        for edge in review.quality?.connections ?? [] {
            guard let a = layout.cameras[edge.a], let b = layout.cameras[edge.b] else { continue }
            context.move(to: a)
            context.addLine(to: b)
            context.strokePath()
        }
        context.setFillColor(CGColor(red: 0.1, green: 0.4, blue: 0.75, alpha: 1))
        for point in layout.cameras.values {
            context.fillEllipse(in: CGRect(x: point.x - 2, y: point.y - 2, width: 4, height: 4))
        }
        context.restoreGState()
        y += 290
    }

    func histogram(_ counts: [Int]) {
        guard counts.count == 9 else { return }
        ensure(185)
        let maxCount = max(1, counts.max() ?? 1)
        context.setFillColor(CGColor(red: 0.1, green: 0.4, blue: 0.75, alpha: 1))
        for index in counts.indices {
            let x = 40 + Double(index) * 57
            let bar = Double(counts[index]) / Double(maxCount) * 120
            context.fill(CGRect(x: x, y: height - y - 140, width: 43, height: bar))
            _ = text(String(counts[index]), x: x, top: y + 127 - bar, width: 50, size: 8)
            _ = text(QualityReportContent.errorLabels[index], x: x, top: y + 146, width: 54, size: 8)
        }
        y += 180
    }

    private func ensure(_ needed: Double) { if page == 0 || y + needed > 795 { newPage() } }

    private func attributed(_ value: String, size: Double, bold: Bool, white: Bool = false) -> NSAttributedString {
        let font = CTFontCreateWithName((bold ? "Helvetica-Bold" : "Helvetica") as CFString, size, nil)
        return NSAttributedString(
            string: value,
            attributes: [
                NSAttributedString.Key(kCTFontAttributeName as String): font,
                NSAttributedString.Key(kCTForegroundColorAttributeName as String): CGColor(
                    gray: white ? 1 : 0.15, alpha: 1),
            ])
    }

    private func measure(_ value: String, width: Double, size: Double, bold: Bool = false) -> Double {
        let setter = CTFramesetterCreateWithAttributedString(attributed(value, size: size, bold: bold))
        return ceil(
            CTFramesetterSuggestFrameSizeWithConstraints(
                setter, CFRange(location: 0, length: 0), nil,
                CGSize(width: width, height: 10000), nil
            ).height) + 3
    }

    @discardableResult
    private func text(
        _ value: String, x: Double, top: Double, width: Double, size: Double, bold: Bool = false, white: Bool = false
    ) -> Double {
        let string = attributed(value, size: size, bold: bold, white: white)
        let setter = CTFramesetterCreateWithAttributedString(string)
        let h =
            ceil(
                CTFramesetterSuggestFrameSizeWithConstraints(
                    setter, CFRange(location: 0, length: 0), nil,
                    CGSize(width: width, height: 10000), nil
                ).height) + 3
        let path = CGPath(rect: CGRect(x: x, y: height - top - h, width: width, height: h), transform: nil)
        context.saveGState()
        context.textMatrix = .identity
        CTFrameDraw(CTFramesetterCreateFrame(setter, CFRange(location: 0, length: 0), path, nil), context)
        context.restoreGState()
        return h
    }
}
