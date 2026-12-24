import AppKit

// All coordinates are Finder points. Finder supplies the real icons and names.
let width = 600
let height = 348
let directory = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)

func rgb(_ hex: Int) -> NSColor {
    NSColor(srgbRed: CGFloat(hex >> 16) / 255, green: CGFloat((hex >> 8) & 255) / 255,
            blue: CGFloat(hex & 255) / 255, alpha: 1)
}

func label(_ text: String, centerY: CGFloat, font: NSFont, color: NSColor) {
    let string = NSAttributedString(string: text, attributes: [.font: font, .foregroundColor: color])
    let size = string.size()
    precondition(size.width < CGFloat(width - 30))
    string.draw(at: NSPoint(x: (CGFloat(width) - size.width) / 2, y: CGFloat(height) - centerY - size.height / 2))
}

func paint(_ scale: Int) throws {
    let bitmap = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: width * scale, pixelsHigh: height * scale,
                                 bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
                                 colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    let canvas = NSGraphicsContext(bitmapImageRep: bitmap)!
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = canvas
    let ctx = canvas.cgContext
    ctx.scaleBy(x: CGFloat(scale), y: CGFloat(scale))
    NSGradient(starting: rgb(0xFCFDFF), ending: rgb(0xEAF3FF))!
        .draw(in: NSRect(x: 0, y: 0, width: width, height: height), angle: -90)
    label("安装 NightPrint", centerY: 46, font: .systemFont(ofSize: 25, weight: .bold), color: rgb(0x122444))
    label("将左侧的 NightPrint 拖到右侧的「应用程序」文件夹", centerY: 81,
          font: .systemFont(ofSize: 14), color: rgb(0x405473))

    // The arrow stays entirely inside the empty gap between the two 112 pt icons.
    let arrow = NSBezierPath()
    arrow.move(to: NSPoint(x: 252, y: 171))
    arrow.line(to: NSPoint(x: 346, y: 171))
    arrow.move(to: NSPoint(x: 326, y: 191))
    arrow.line(to: NSPoint(x: 346, y: 171))
    arrow.line(to: NSPoint(x: 326, y: 151))
    arrow.lineWidth = 6
    arrow.lineCapStyle = .round
    arrow.lineJoinStyle = .round
    rgb(0x1876E9).setStroke()
    arrow.stroke()

    rgb(0xCEDFF1).setFill()
    NSBezierPath(rect: NSRect(x: 38, y: 62, width: 524, height: 1)).fill()
    label("复制完成后，从「应用程序」中打开 NightPrint", centerY: 310,
          font: .systemFont(ofSize: 13), color: rgb(0x506887))
    NSGraphicsContext.restoreGraphicsState()
    bitmap.size = NSSize(width: width, height: height)
    let filename = scale == 1 ? "Install.png" : "Install@2x.png"
    try bitmap.representation(using: .png, properties: [:])!.write(to: directory.appendingPathComponent(filename))
}

try paint(1)
try paint(2)
