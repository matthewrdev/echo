import AppKit

enum EchoMenuIcon {
    static func makeImage(frame: Int? = nil) -> NSImage {
        // Trace the facets of assets/echo-icon.png with heavier strokes for menu bar sizes.
        let image = NSImage(size: NSSize(width: frame == nil ? 22 : 38, height: 16), flipped: true) { _ in
            let peak = NSPoint(x: 13.5, y: 1.5)
            let ridge = NSPoint(x: 6.5, y: 7.5)
            let foot = NSPoint(x: 9.5, y: 14.5)
            let corner = NSPoint(x: 20.5, y: 14.5)
            let junction = NSPoint(x: 10.5, y: 11.25)
            let outline = NSBezierPath()
            outline.move(to: NSPoint(x: 1.5, y: 14.5))
            outline.line(to: ridge)
            outline.line(to: NSPoint(x: 9.25, y: 8.5))
            outline.line(to: peak)
            outline.line(to: corner)
            outline.close()
            outline.lineJoinStyle = .round
            outline.lineWidth = 1.4
            NSColor.black.setStroke()
            outline.stroke()

            let facets = NSBezierPath()
            facets.move(to: ridge)
            facets.line(to: foot)
            facets.line(to: peak)
            facets.move(to: NSPoint(x: 17, y: 8))
            facets.line(to: junction)
            facets.line(to: corner)
            facets.lineJoinStyle = .round
            facets.lineWidth = 1.1
            facets.stroke()
            if let frame {
                let angle = CGFloat(frame * 30)
                let spinner = NSBezierPath()
                spinner.appendArc(withCenter: NSPoint(x: 31, y: 8), radius: 5, startAngle: angle, endAngle: angle + 255)
                spinner.lineWidth = 1.8
                spinner.lineCapStyle = .round
                spinner.stroke()
            }
            return true
        }
        image.isTemplate = true
        return image
    }
}
