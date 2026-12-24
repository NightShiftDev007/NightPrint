import AppKit

// All coordinates are Finder points. Finder supplies the real icons and names.
let width = 640
let height = 396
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

// Artwork uses a top-left origin, matching Finder's icon coordinates.
func p(_ x: CGFloat, _ y: CGFloat) -> NSPoint { NSPoint(x: x, y: CGFloat(height)-y) }
func rect(_ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat) -> NSRect {
    NSRect(x: x, y: CGFloat(height)-y-h, width: w, height: h)
}
func shape(_ points: [NSPoint]) -> NSBezierPath {
    let path = NSBezierPath()
    guard let start = points.first else { return path }
    path.move(to: start)
    for point in points.dropFirst() { path.line(to: point) }
    path.close()
    return path
}
func fill(_ path: NSBezierPath, _ color: Int, _ alpha: CGFloat = 1) {
    rgb(color).withAlphaComponent(alpha).setFill()
    path.fill()
}
func gradient(_ path: NSBezierPath, _ a: Int, _ b: Int, _ angle: CGFloat = -90) {
    NSGradient(starting: rgb(a), ending: rgb(b))!.draw(in: path, angle: angle)
}
func panel(_ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat, _ radius: CGFloat) -> NSBezierPath {
    NSBezierPath(roundedRect: rect(x, y, w, h), xRadius: radius, yRadius: radius)
}
func star(_ x: CGFloat, _ y: CGFloat, _ r: CGFloat, _ color: Int) {
    let path = NSBezierPath()
    path.move(to: p(x, y-r))
    for (dx, dy) in [(1,0),(0,1),(-1,0),(0,-1)] {
        let c = p(x + r * CGFloat(dx+dy) * 0.22, y + r * CGFloat(dy-dx) * 0.22)
        path.curve(to: p(x+r*CGFloat(dx), y+r*CGFloat(dy)), controlPoint1: c, controlPoint2: c)
    }
    fill(path, color)
}

func banner() {
    let sky = NSBezierPath(rect: rect(0,0,640,164))
    NSGraphicsContext.saveGraphicsState()
    sky.addClip()
    gradient(sky, 0x10183F, 0x254ED2, -16)
    for i in 0..<77 {
        let x = CGFloat((i*151+17)%640), y = CGFloat((i*i*41+29*i+8)%158)
        if x < 336 && y > 29 && y < 128 { continue }
        let r: CGFloat = i % 4 == 0 ? 1.1 : 0.65
        fill(NSBezierPath(ovalIn: rect(x,y,r*2,r*2)),0xB6F5FF,0.68)
    }
    for i in 0..<3 {
        let a = CGFloat(i)*16
        let wave = NSBezierPath()
        wave.move(to: p(-10,123+a))
        wave.curve(to: p(410,95+a), controlPoint1: p(217,211+a), controlPoint2: p(289,124+a))
        wave.curve(to: p(656,49+a), controlPoint1: p(530,60+a), controlPoint2: p(565,144+a))
        wave.line(to: p(656,170)); wave.line(to: p(-10,170)); wave.close()
        gradient(wave, [0x2445B0,0x215CC2,0x1A3695][i], [0x458BFF,0x21BBF1,0x1268DA][i], 0)
    }
    // Crescent and pinpoints repeat the motif on the app icon.
    let moon = NSBezierPath()
    moon.move(to: p(417,22))
    moon.curve(to: p(437,67), controlPoint1: p(397,49), controlPoint2: p(418,68))
    moon.curve(to: p(417,22), controlPoint1: p(390,101), controlPoint2: p(364,28))
    gradient(moon,0xFFFFFF,0x88EFFF)
    star(433,39,10,0xFFDF69)
    star(369,67,5,0x94EAFF)
    star(589,45,7,0xFFE683)
    star(607,98,4,0xFFFFFF)
    star(318,34,4,0x8FE4FF)

    // Printer, back feed, paper tray and a little landscape print.
    fill(panel(457,47,88,41,8),0x102A78)
    gradient(panel(465,22,72,52,5),0xFFFFFF,0xBBDEFF)
    fill(panel(476,33,39,4,2),0x709CF9)
    fill(panel(476,42,50,3,1.5),0xA4BFF4)
    fill(panel(438,69,126,60,14),0x0B246B,0.4)
    gradient(panel(438,63,126,59,13),0x4278F7,0x0B277F)
    gradient(panel(438,56,126,54,13),0x80F1FF,0x1689FF)
    fill(panel(449,67,15,5,2.5),0x1457BC)
    fill(panel(545,66,7,7,3.5),0xBDFFE9)
    fill(panel(452,85,98,19,9.5),0x123579)
    fill(panel(457,91,88,8,4),0x081955)
    let paper = shape([p(466,95),p(536,95),p(553,150),p(449,150)])
    NSGraphicsContext.saveGraphicsState()
    let shadow = NSShadow()
    shadow.shadowColor = rgb(0x091852).withAlphaComponent(0.38)
    shadow.shadowOffset = NSSize(width: 0, height: -4)
    shadow.shadowBlurRadius = 7
    shadow.set()
    gradient(paper,0xB7E6FF,0xFFFFFF)
    NSGraphicsContext.restoreGraphicsState()
    gradient(shape([p(471,102),p(531,102),p(542,141),p(460,141)]),0x4562D5,0x8DEFFF)
    fill(NSBezierPath(ovalIn: rect(508,108,13,13)),0xFFE883)
    fill(shape([p(463,132),p(486,114),p(504,131),p(517,123),p(542,141),p(460,141)]),0x3265CD)
    fill(shape([p(460,141),p(481,129),p(497,136),p(522,119),p(540,134),p(542,141)]),0x173895)
    star(425,110,7,0xFFF2A9)
    star(579,129,5,0x9AEBFF)

    let night = NSAttributedString(string: "Night", attributes: [.font: NSFont.systemFont(ofSize: 46, weight: .bold), .foregroundColor: NSColor.white])
    let printWord = NSAttributedString(string: "Print", attributes: [.font: NSFont.systemFont(ofSize: 46, weight: .bold), .foregroundColor: rgb(0x6BE1FF)])
    night.draw(at: p(42,89))
    printWord.draw(at: p(42+night.size().width,89))
    let caption = NSAttributedString(string: "批量打印   ·   智能排版   ·   离线识别", attributes: [.font: NSFont.systemFont(ofSize: 14, weight: .medium), .foregroundColor: rgb(0xD9EAFF)])
    caption.draw(at: p(45,116))
    NSGraphicsContext.restoreGraphicsState()
}

func paint(_ scale: Int, preview: Bool = false) throws {
    let bitmap = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: width * scale, pixelsHigh: height * scale,
                                 bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
                                 colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    let canvas = NSGraphicsContext(bitmapImageRep: bitmap)!
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = canvas
    let ctx = canvas.cgContext
    ctx.scaleBy(x: CGFloat(scale), y: CGFloat(scale))
    gradient(NSBezierPath(rect: rect(0,0,640,396)),0xFFFFFF,0xF1F7FF)
    banner()
    let arrow = shape([p(227,237),p(361,237),p(361,217),p(413,246),
                       p(361,275),p(361,255),p(227,255)])
    gradient(arrow, 0x42C6FC, 0x285AF2, 0)
    fill(panel(212,237,8,18,2),0x72D8FF)
    fill(panel(201,237,4,18,2),0xAFE8FF)
    label("将 NightPrint 拖到右侧的「应用程序」文件夹", centerY: 358,
          font: .systemFont(ofSize: 15, weight: .medium), color: rgb(0x314564))
    // Optional build illustration for the guide. Never bake icons into the Finder backdrop.
    if preview {
        let app = NSImage(contentsOfFile: CommandLine.arguments[2])!
        let folder = NSWorkspace.shared.icon(forFile: "/Applications")
        for (x, icon, title) in [(CGFloat(129),app,"NightPrint"),(CGFloat(511),folder,"应用程序")] {
            icon.draw(in: rect(x-54,192,108,108))
            let text = NSAttributedString(string: title, attributes: [.font: NSFont.systemFont(ofSize: 13), .foregroundColor: rgb(0x141D2B)])
            text.draw(at: p(x-text.size().width/2,321))
        }
    }
    NSGraphicsContext.restoreGraphicsState()
    bitmap.size = NSSize(width: width, height: height)
    let filename = preview ? "Preview.png" : (scale == 1 ? "Install.png" : "Install@2x.png")
    try bitmap.representation(using: .png, properties: [:])!.write(to: directory.appendingPathComponent(filename))
}

try paint(1)
try paint(2)
if CommandLine.arguments.count > 2 { try paint(2, preview: true) }
