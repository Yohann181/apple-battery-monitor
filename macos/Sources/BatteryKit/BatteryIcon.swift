import AppKit

/// Severity of a level, from the user's notification thresholds (same rule as on Windows).
public enum BatteryBand: String, Sendable {
    case normal, low, critical

    public static func classify(_ percent: Int, settings: NotificationSettings) -> BatteryBand {
        if percent <= settings.important.percent { return .critical }
        if percent <= settings.warning.percent { return .low }
        return .normal
    }
}

/// Draws the menu bar battery, in the style of macOS's own battery indicator. Normal levels use a
/// template image (black or white automatically, like every menu bar icon); low and critical
/// levels are drawn in colour.
public enum BatteryIcon {
    /// Size of the glyph in points (the menu bar is 22 pt high).
    public static let size = NSSize(width: 27, height: 13)

    /// - Parameters:
    ///   - percent: level to draw, nil for "no current level" (outline and a dash).
    ///   - charging: draws a bolt.
    public static func image(percent: Int?, band: BatteryBand, charging: Bool) -> NSImage {
        let colored = percent != nil && !charging && band != .normal
        let image = NSImage(size: size, flipped: false) { rect in
            draw(in: rect, percent: percent, band: band, charging: charging, colored: colored)
            return true
        }
        image.isTemplate = !colored
        image.accessibilityDescription = percent.map { "Batterie \($0) %" } ?? "Batterie : niveau inconnu"
        return image
    }

    private static func draw(in rect: NSRect, percent: Int?, band: BatteryBand, charging: Bool, colored: Bool) {
        let ink = NSColor.black
        let body = NSRect(x: 0.75, y: 0.75, width: rect.width - 4.25, height: rect.height - 1.5)
        let outline = NSBezierPath(roundedRect: body, xRadius: 3.6, yRadius: 3.6)
        outline.lineWidth = 1.1
        (colored ? NSColor.labelColor : ink).withAlphaComponent(percent == nil ? 0.5 : 0.45).setStroke()
        outline.stroke()

        // Terminal nub.
        let nub = NSBezierPath(roundedRect: NSRect(x: body.maxX + 1, y: rect.midY - 2.2, width: 1.6, height: 4.4), xRadius: 0.8, yRadius: 0.8)
        (colored ? NSColor.labelColor : ink).withAlphaComponent(0.45).setFill()
        nub.fill()

        let inner = body.insetBy(dx: 2, dy: 2)
        guard let percent else {
            let dash = NSRect(x: inner.midX - 3.5, y: inner.midY - 0.75, width: 7, height: 1.5)
            ink.withAlphaComponent(0.55).setFill()
            NSBezierPath(roundedRect: dash, xRadius: 0.75, yRadius: 0.75).fill()
            return
        }

        let width = max(1.5, inner.width * CGFloat(min(max(percent, 0), 100)) / 100)
        let fill = NSRect(x: inner.minX, y: inner.minY, width: width, height: inner.height)
        let fillColor: NSColor = switch (colored, band) {
        case (true, .critical): .systemRed
        case (true, .low): .systemOrange
        default: ink
        }
        fillColor.setFill()
        NSBezierPath(roundedRect: fill, xRadius: 1.8, yRadius: 1.8).fill()

        if charging {
            // Bolt with a transparent halo so it reads over the fill.
            let bolt = boltPath(in: NSRect(x: body.midX - 4, y: body.minY + 0.5, width: 8, height: body.height - 1))
            NSGraphicsContext.current?.saveGraphicsState()
            NSGraphicsContext.current?.compositingOperation = .destinationOut
            bolt.lineWidth = 2.2
            bolt.lineJoinStyle = .round
            NSColor.black.setStroke()
            bolt.stroke()
            NSGraphicsContext.current?.restoreGraphicsState()
            ink.setFill()
            bolt.fill()
        }
    }

    private static func boltPath(in r: NSRect) -> NSBezierPath {
        func p(_ x: CGFloat, _ y: CGFloat) -> NSPoint { NSPoint(x: r.minX + x * r.width, y: r.minY + (1 - y) * r.height) }
        let path = NSBezierPath()
        path.move(to: p(0.64, 0))
        path.line(to: p(0.06, 0.58))
        path.line(to: p(0.44, 0.58))
        path.line(to: p(0.34, 1))
        path.line(to: p(0.94, 0.40))
        path.line(to: p(0.56, 0.40))
        path.close()
        return path
    }

    /// PNG of an icon at a given scale, for previews and tests.
    public static func pngData(_ image: NSImage, scale: CGFloat = 2, appearance: NSAppearance? = nil) -> Data? {
        let pixels = NSSize(width: image.size.width * scale, height: image.size.height * scale)
        guard let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(pixels.width), pixelsHigh: Int(pixels.height),
                                         bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
                                         colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0) else { return nil }
        rep.size = image.size
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
        let draw = { image.draw(in: NSRect(origin: .zero, size: image.size)) }
        if let appearance { appearance.performAsCurrentDrawingAppearance(draw) } else { draw() }
        NSGraphicsContext.restoreGraphicsState()
        return rep.representation(using: .png, properties: [:])
    }
}
