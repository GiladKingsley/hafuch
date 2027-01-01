import AppKit
// Draws the app icon into an .iconset folder.
let out = URL(fileURLWithPath: CommandLine.arguments[1])
try FileManager.default.createDirectory(at: out, withIntermediateDirectories: true)
for size in [16, 32, 128, 256, 512] { for scale in [1, 2] {
    let px = CGFloat(size * scale)
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(px), pixelsHigh: Int(px), bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    let tile = NSRect(x: px * 0.1, y: px * 0.1, width: px * 0.8, height: px * 0.8)
    NSColor(red: 0.29, green: 0.18, blue: 0.13, alpha: 1).setFill()
    NSBezierPath(roundedRect: tile, xRadius: px * 0.18, yRadius: px * 0.18).fill()
    let style = NSMutableParagraphStyle(); style.alignment = .center
    let text = NSAttributedString(string: "Aא", attributes: [.font: NSFont.systemFont(ofSize: px * 0.38, weight: .semibold), .foregroundColor: NSColor(red: 0.98, green: 0.93, blue: 0.85, alpha: 1), .paragraphStyle: style])
    let h = text.size().height
    text.draw(in: NSRect(x: tile.minX, y: tile.midY - h / 2, width: tile.width, height: h))
    try rep.representation(using: .png, properties: [:])!.write(to: out.appendingPathComponent("icon_\(size)x\(size)\(scale == 2 ? "@2x" : "").png"))
} }
