import SwiftUI
import ScreenCaptureKit

let mint = Color(red: 0.37, green: 0.95, blue: 0.76)
let blue = Color(red: 0.44, green: 0.76, blue: 1)
let lilac = Color(red: 0.76, green: 0.65, blue: 1)
let paper = Color(red: 0.065, green: 0.083, blue: 0.116)
let muted = Color(red: 0.64, green: 0.70, blue: 0.79)

struct Reading {
    var fps: Double?
    var cpu: Double?
    var gpu: Double?
}

func formatted(_ value: Double?) -> String {
    guard let value else { return "—" }
    return String(Int(value.rounded()))
}

@MainActor
final class Monitor: ObservableObject {
    @Published var current = Reading()
    @Published var history = [Reading]()
    @Published var windows = [SCWindow]()
    @Published var selected: CGWindowID = 0
    @Published var status = "選取遊戲視窗即可估算 FPS。只統計畫面更新時間。"
    @Published var showHUD = true { didSet { onChange?() } }
    @Published var small = false { didSet { onChange?() } }
    @Published var loading = false
    @Published var denied = false
    var onChange: (() -> Void)?
    var targetFrame: CGRect?
    private var source: WindowStream?
    private var cpu = CPUCounter()
    private var generation = 0
    private var timer: Timer?

    func run() {
        _ = cpu.read()
        let t = Timer(timeInterval: 1, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.sample() }
        }
        t.tolerance = 0.05
        timer = t
        RunLoop.main.add(t, forMode: .common)
    }

    func sample() {
        let now = ProcessInfo.processInfo.systemUptime
        current = Reading(fps: source?.clock.fps(at: now), cpu: cpu.read(), gpu: GPUCounter.read())
        history.append(current)
        if history.count > 60 { history.removeFirst(history.count - 60) }
        if selected != 0,
           let info = CGWindowListCopyWindowInfo([.optionIncludingWindow], selected) as? [[String: Any]],
           let fields = info.first?[kCGWindowBounds as String] as? NSDictionary,
           let frame = CGRect(dictionaryRepresentation: fields) {
            targetFrame = frame
        }
        onChange?()
    }

    func refresh() {
        if loading { return }
        loading = true
        denied = false
        Task {
            defer { loading = false }
            do {
                let content = try await SCShareableContent.excludingDesktopWindows(true, onScreenWindowsOnly: true)
                windows = content.windows.filter { window in
                    guard let owner = window.owningApplication else { return false }
                    return owner.processID != ProcessInfo.processInfo.processIdentifier &&
                        window.windowLayer == 0 && window.frame.width >= 160 && window.frame.height >= 90
                }.sorted { $0.frame.width * $0.frame.height > $1.frame.width * $1.frame.height }
                if selected != 0 && !windows.contains(where: { $0.windowID == selected }) {
                    select(0)
                }
                if selected == 0 {
                    status = windows.isEmpty ? "找不到遊戲視窗，請先開啟遊戲並重新整理。" : "請從清單選擇遊戲。停止監測可結束擷取。"
                }
            } catch {
                denied = !CGPreflightScreenCaptureAccess()
                status = denied ? "請在「隱私權與安全性」允許螢幕錄製，重開本程式後再選取。" : "無法取得視窗清單，請重新整理。"
            }
        }
    }

    func select(_ id: CGWindowID) {
        generation += 1
        let token = generation
        let previous = source
        previous?.failed = nil
        source = nil
        selected = id
        current.fps = nil
        history.removeAll()
        let window = windows.first { $0.windowID == id }
        targetFrame = window?.frame
        onChange?()
        status = window == nil ? "已停止擷取。全機 CPU、GPU 仍持續監測。" : "正在連接遊戲視窗…"
        Task {
            await previous?.stop()
            guard let window, token == generation else { return }
            let next = WindowStream()
            next.failed = { [weak self] in
                guard let self, self.generation == token else { return }
                self.select(0)
                self.status = "遊戲視窗已關閉或擷取中斷，請重新整理後再選取。"
            }
            do {
                try await next.start(window)
                guard token == generation else { await next.stop(); return }
                source = next
                status = "≈ FPS 為視窗更新頻率，受螢幕更新率限制。靜止或無資料時顯示 —。"
            } catch {
                await next.stop()
                if token == generation {
                    select(0)
                    status = "無法擷取此視窗，請檢查螢幕錄製權限或選擇其他視窗。"
                }
            }
        }
    }
}

// Draw with AppKit/Core Graphics. The dashboard must work even without a Metal device.
struct Trace: NSViewRepresentable {
    let points: [Double?]
    let tint: Color
    let limit: Double

    func makeNSView(context: Context) -> TraceView { TraceView(frame: .zero) }
    func updateNSView(_ view: TraceView, context: Context) {
        view.points = points
        view.ink = NSColor(tint)
        view.limit = limit
        view.needsDisplay = true
    }
}

final class TraceView: NSView {
    var points = [Double?]()
    var ink = NSColor.white
    var limit = 100.0
    override var isFlipped: Bool { true }

    override func draw(_ dirtyRect: NSRect) {
        let w = bounds.width - 6
        let h = bounds.height - 6
        guard w > 0, h > 0 else { return }
        let grid = NSBezierPath()
        for fraction: CGFloat in [0, 0.5, 1] {
            let y = 3 + h * fraction
            grid.move(to: NSPoint(x: 3, y: y))
            grid.line(to: NSPoint(x: 3 + w, y: y))
        }
        NSColor.white.withAlphaComponent(0.10).setStroke()
        grid.stroke()
        let line = NSBezierPath()
        line.lineJoinStyle = .round
        line.lineCapStyle = .round
        line.lineWidth = 2
        var last: NSPoint?
        for (i, v) in points.enumerated() {
            guard let v else { last = nil; continue }
            let x = 3 + w * CGFloat(60 - points.count + i) / 59
            let p = NSPoint(x: x, y: 3 + h * CGFloat(1.0 - min(v / limit, 1.0)))
            if last == nil { line.move(to: p) } else { line.line(to: p) }
            last = p
        }
        ink.setStroke()
        line.stroke()
        if let p = last {
            ink.setFill()
            NSBezierPath(ovalIn: NSRect(x: p.x-3, y: p.y-3, width: 6, height: 6)).fill()
        }
    }
}

struct Stat: View {
    let label: String
    let value: Double?
    let tint: Color
    let points: [Double?]

    var body: some View {
        VStack(alignment: .leading, spacing: 9) {
            HStack(alignment: .firstTextBaseline) {
                Text(label).font(.headline).foregroundColor(tint)
                Spacer()
                Text(formatted(value) + "%").font(.system(size: 26, weight: .semibold, design: .rounded)).monospacedDigit()
            }
            Trace(points: points, tint: tint, limit: 100).frame(height: 44)
        }.padding(16).background(.white.opacity(0.055), in: RoundedRectangle(cornerRadius: 13))
    }
}

struct Dashboard: View {
    @ObservedObject var model: Monitor
    var rates: [Double?] { model.history.map(\.fps) }
    var rateLimit: Double {
        let maximum = rates.compactMap { $0 }.max() ?? 0
        return max(60, ceil(maximum / 30) * 30)
    }
    func title(for window: SCWindow) -> String {
        let app = window.owningApplication?.applicationName ?? "App"
        let name = String((window.title ?? "").prefix(60))
        return "\(app)  ·  \(name)  #\(window.windowID)"
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack {
                Image(nsImage: NSApplication.shared.applicationIconImage).resizable().frame(width: 40, height: 40)
                Text("FrameGauge").font(.system(size: 22, weight: .bold, design: .rounded))
                Spacer()
                Text("最近 60 秒").font(.callout).foregroundColor(muted)
            }
            HStack {
                if model.windows.isEmpty {
                    Button(model.loading ? "讀取中…" : "選擇遊戲視窗") { model.refresh() }
                        .buttonStyle(.borderedProminent).tint(mint).foregroundColor(paper).disabled(model.loading)
                } else {
                    Picker("遊戲", selection: Binding(get: { model.selected }, set: { model.select($0) })) {
                        Text("選擇遊戲視窗").tag(CGWindowID(0))
                        ForEach(model.windows, id: \.windowID) { w in
                            Text(verbatim: title(for: w))
                                .lineLimit(1).tag(w.windowID)
                        }
                    }.labelsHidden().frame(maxWidth: .infinity)
                    Button { model.refresh() } label: { Image(systemName: "arrow.clockwise") }
                        .help("重新整理視窗清單").disabled(model.loading)
                    Button("停止監測") { model.select(0) }.disabled(model.selected == 0)
                }
                if model.denied {
                    Button("開啟系統設定") {
                        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture") {
                            NSWorkspace.shared.open(url)
                        }
                    }
                }
            }.controlSize(.large)
            Text(model.status).font(.system(size: 12)).foregroundColor(muted).frame(height: 32, alignment: .topLeading).fixedSize(horizontal: false, vertical: true)
            VStack(alignment: .leading, spacing: 9) {
                HStack(alignment: .firstTextBaseline) {
                    Text(formatted(model.current.fps)).font(.system(size: 48, weight: .bold, design: .rounded)).monospacedDigit()
                    Text("≈ FPS").font(.headline).foregroundColor(mint)
                    Spacer()
                    if let fps = model.current.fps, fps > 0 {
                        Text(String(format: "%.1f ms / 幀", 1000 / fps)).monospacedDigit().foregroundColor(muted)
                    }
                }
                Trace(points: rates, tint: mint, limit: rateLimit).frame(height: 70)
            }.padding(16).background(.white.opacity(0.055), in: RoundedRectangle(cornerRadius: 13))
            HStack(spacing: 12) {
                Stat(label: "CPU", value: model.current.cpu, tint: blue, points: model.history.map(\.cpu))
                Stat(label: "GPU", value: model.current.gpu, tint: lilac, points: model.history.map(\.gpu))
            }
            HStack {
                Toggle("左上角浮窗", isOn: $model.showHUD)
                Spacer()
                Toggle("只顯示 FPS", isOn: $model.small)
            }.toggleStyle(.switch).tint(mint).controlSize(.small)
            Text("CPU、GPU 為全機使用率。若遊戲遮住浮窗，請切換至無邊框視窗。")
                .font(.system(size: 12)).foregroundColor(muted)
        }
        .foregroundColor(.white).padding(22).frame(width: 502).background(paper)
        .preferredColorScheme(.dark)
    }
}

struct HUD: View {
    @ObservedObject var model: Monitor

    func metric(_ name: String, _ text: String, _ color: Color) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 6) {
            Text(name).font(.system(size: 12, weight: .bold)).foregroundColor(color)
            Text(text).font(.system(size: 20, weight: .bold, design: .rounded)).monospacedDigit().foregroundColor(.white)
        }
    }
    var body: some View {
        HStack(spacing: 14) {
            metric("≈ FPS", formatted(model.current.fps), mint)
            if !model.small {
                metric("CPU", formatted(model.current.cpu) + "%", blue)
                metric("GPU", formatted(model.current.gpu) + "%", lilac)
            }
        }.padding(.horizontal, 13).frame(height: 42)
         .background(paper.opacity(0.91), in: RoundedRectangle(cornerRadius: 10))
         .overlay(RoundedRectangle(cornerRadius: 10).stroke(.white.opacity(0.17)))
         .frame(maxWidth: .infinity, alignment: .leading).padding(1)
    }
}
