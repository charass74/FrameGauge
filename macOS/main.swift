import AppKit
import SwiftUI

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {
    private let model = Monitor()
    private let panel = NSPanel(contentRect: NSRect(x: 0, y: 0, width: 346, height: 44),
                                styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
    private var window: NSWindow!
    private var item: NSStatusItem!
    private var toggleItem: NSMenuItem!

    func applicationDidFinishLaunching(_ notification: Notification) {
        let quit = NSMenuItem(title: "退出 FrameGauge", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        let menu = NSMenu()
        let top = NSMenuItem()
        let applicationMenu = NSMenu()
        applicationMenu.addItem(quit)
        top.submenu = applicationMenu
        menu.addItem(top)
        NSApp.mainMenu = menu
        item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        item.button?.image = NSImage(systemSymbolName: "waveform.path.ecg", accessibilityDescription: "FrameGauge")
        let status = NSMenu()
        status.addItem(withTitle: "開啟 FrameGauge", action: #selector(openWindow), keyEquivalent: "").target = self
        toggleItem = status.addItem(withTitle: "左上角浮窗", action: #selector(toggle), keyEquivalent: "")
        toggleItem.target = self
        status.addItem(.separator())
        status.addItem(withTitle: "退出 FrameGauge", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        item.menu = status

        window = NSWindow(contentViewController: NSHostingController(rootView: Dashboard(model: model)))
        window.title = "FrameGauge"
        window.styleMask = [.titled, .closable, .miniaturizable]
        window.appearance = NSAppearance(named: .darkAqua)
        window.isReleasedWhenClosed = false
        window.center()
        panel.backgroundColor = .clear
        panel.isOpaque = false
        panel.hasShadow = false
        panel.hidesOnDeactivate = false
        panel.isFloatingPanel = true
        panel.ignoresMouseEvents = true
        panel.level = NSWindow.Level(rawValue: NSWindow.Level.statusBar.rawValue + 1)
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        panel.contentView = NSHostingView(rootView: HUD(model: model))
        model.onChange = { [weak self] in self?.updateHUD() }
        model.run()
        openWindow()
        updateHUD()

        if CommandLine.arguments.contains("--smoke-test") {
            DispatchQueue.main.asyncAfter(deadline: .now() + 2) { [self] in
                precondition(window.isVisible && panel.isVisible && panel.ignoresMouseEvents)
                precondition(window.frame.height > 420 && window.frame.width >= 490)
                precondition(model.current.cpu != nil && model.current.fps == nil)
                precondition(panel.frame.minX == screenForTarget().visibleFrame.minX + 12)
                print("Dashboard \(window.frame), HUD \(panel.frame), CPU \(String(describing: model.current.cpu))")
                model.showHUD = false
                precondition(!panel.isVisible)
                model.showHUD = true
                precondition(panel.isVisible)
                NSApp.terminate(nil)
            }
        }
    }

    private func screenForTarget() -> NSScreen {
        let screens = NSScreen.screens
        let main = screens[0]
        guard let r = model.targetFrame else { return main }
        let center = NSPoint(x: r.midX, y: main.frame.maxY - r.midY)
        return screens.first { $0.frame.contains(center) } ?? main
    }

    private func updateHUD() {
        toggleItem.state = model.showHUD ? .on : .off
        guard model.showHUD, !NSScreen.screens.isEmpty else { panel.orderOut(nil); return }
        let area = screenForTarget().visibleFrame
        panel.setFrameTopLeftPoint(NSPoint(x: area.minX + 12, y: area.maxY - 12))
        if !panel.isVisible { panel.orderFrontRegardless() }
    }

    @objc private func toggle() { model.showHUD.toggle() }
    @objc private func openWindow() {
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        openWindow()
        return true
    }
}

@main
struct FrameGaugeApp {
    @MainActor static func main() {
        if CommandLine.arguments.contains("--self-test") {
            testMetrics()
            return
        }
        let app = NSApplication.shared
        let delegate = AppDelegate()
        app.setActivationPolicy(.regular)
        app.delegate = delegate
        withExtendedLifetime(delegate) { app.run() }
    }
}
