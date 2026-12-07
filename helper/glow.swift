// claudedeck-glow: shows a soft coloured glow around the frontmost iTerm2 window for about one second.
// Use: claudedeck-glow "#rrggbb"
// The glow is a transparent window above the screen. Clicks go through it and it never takes the focus.
import Cocoa

func parseColor(_ text: String) -> NSColor {
    var hex = text.trimmingCharacters(in: CharacterSet(charactersIn: "# "))
    if hex.count != 6 { hex = "ffffff" }
    let value = UInt32(hex, radix: 16) ?? 0xffffff
    let color = NSColor(srgbRed: CGFloat((value >> 16) & 0xff) / 255, green: CGFloat((value >> 8) & 0xff) / 255, blue: CGFloat(value & 0xff) / 255, alpha: 1)
    // A dark or grey project colour gives a glow that you cannot see. Make it bright.
    var h: CGFloat = 0, s: CGFloat = 0, b: CGFloat = 0, a: CGFloat = 0
    color.getHue(&h, saturation: &s, brightness: &b, alpha: &a)
    if s < 0.15 { return NSColor.white }
    return NSColor(hue: h, saturation: max(s, 0.55), brightness: max(b, 0.95), alpha: 1)
}

// The frame of the frontmost iTerm2 window, in screen points with the origin at the top left of the main display.
func frontTerminalFrame() -> CGRect? {
    let options: CGWindowListOption = [.optionOnScreenOnly, .excludeDesktopElements]
    guard let list = CGWindowListCopyWindowInfo(options, kCGNullWindowID) as? [[String: Any]] else { return nil }
    for info in list { // The list is in order from front to back.
        guard (info[kCGWindowOwnerName as String] as? String) == "iTerm2",
              (info[kCGWindowLayer as String] as? Int) == 0,
              let bounds = info[kCGWindowBounds as String] as? [String: CGFloat],
              let w = bounds["Width"], let h = bounds["Height"], w > 120, h > 80 else { continue }
        return CGRect(x: bounds["X"] ?? 0, y: bounds["Y"] ?? 0, width: w, height: h)
    }
    return nil
}

let color = parseColor(CommandLine.arguments.count > 1 ? CommandLine.arguments[1] : "#ffffff")
Thread.sleep(forTimeInterval: 0.12) // Give the window time to come to the front.
guard let target = frontTerminalFrame(), let mainScreen = NSScreen.screens.first else { exit(1) }
print("\(Int(target.minX)),\(Int(target.minY)),\(Int(target.width)),\(Int(target.height))")
fflush(stdout)

let margin: CGFloat = 44
let cocoaY = mainScreen.frame.height - target.minY - target.height // Cocoa has its origin at the bottom left.
let frame = CGRect(x: target.minX - margin, y: cocoaY - margin, width: target.width + margin * 2, height: target.height + margin * 2)

let app = NSApplication.shared
app.setActivationPolicy(.accessory)

let window = NSWindow(contentRect: frame, styleMask: .borderless, backing: .buffered, defer: false)
window.isOpaque = false
window.backgroundColor = .clear
window.hasShadow = false
window.ignoresMouseEvents = true
window.level = .screenSaver
window.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]

let view = NSView(frame: CGRect(origin: .zero, size: frame.size))
view.wantsLayer = true
let rect = CGRect(x: margin, y: margin, width: target.width, height: target.height)
let path = CGPath(roundedRect: rect.insetBy(dx: -3, dy: -3), cornerWidth: 14, cornerHeight: 14, transform: nil)

func ring(width: CGFloat, radius: CGFloat, opacity: Float) -> CAShapeLayer {
    let layer = CAShapeLayer()
    layer.path = path
    layer.fillColor = nil
    layer.strokeColor = color.cgColor
    layer.lineWidth = width
    layer.shadowColor = color.cgColor
    layer.shadowRadius = radius
    layer.shadowOpacity = 1
    layer.shadowOffset = .zero
    layer.opacity = opacity
    return layer
}

let container = CALayer()
container.frame = view.bounds
container.addSublayer(ring(width: 18, radius: 34, opacity: 0.6)) // The wide soft glow.
container.addSublayer(ring(width: 7, radius: 14, opacity: 1))    // The sharp bright line.
container.opacity = 0
view.layer?.addSublayer(container)
window.contentView = view
window.orderFrontRegardless()

let animation = CAKeyframeAnimation(keyPath: "opacity")
animation.values = [0, 1, 1, 0]
animation.keyTimes = [0, 0.15, 0.55, 1]
animation.duration = 1.3
animation.timingFunctions = [CAMediaTimingFunction(name: .easeOut), CAMediaTimingFunction(name: .linear), CAMediaTimingFunction(name: .easeIn)]
container.add(animation, forKey: "glow")

DispatchQueue.main.asyncAfter(deadline: .now() + 1.35) { exit(0) }
app.run()
