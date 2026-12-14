import Foundation
import Darwin
import IOKit
import ScreenCaptureKit
import CoreMedia

struct CPUCounter {
    private var previous: [UInt32]?

    mutating func read() -> Double? {
        var info = host_cpu_load_info_data_t()
        var count = mach_msg_type_number_t(MemoryLayout.size(ofValue: info) / MemoryLayout<integer_t>.size)
        let capacity = Int(count)
        let host = mach_host_self()
        defer { mach_port_deallocate(mach_task_self_, host) }
        let result = withUnsafeMutablePointer(to: &info) { pointer in
            pointer.withMemoryRebound(to: integer_t.self, capacity: capacity) {
                host_statistics(host, HOST_CPU_LOAD_INFO, $0, &count)
            }
        }
        guard result == KERN_SUCCESS else { return nil }
        let t = info.cpu_ticks
        return update([t.0, t.1, t.2, t.3])
    }

    mutating func update(_ ticks: [UInt32]) -> Double? {
        defer { previous = ticks }
        guard let old = previous else { return nil }
        let delta = zip(ticks, old).map { Double($0 &- $1) }
        let total = delta.reduce(0, +)
        guard total > 0 else { return nil }
        return 100 * (1 - delta[Int(CPU_STATE_IDLE)] / total)
    }
}

enum GPUCounter {
    static func percent(_ stats: [String: Any]) -> Double? {
        for key in ["Device Utilization %", "GPU Activity(%)", "GPU Activity %"] {
            if let n = stats[key] as? NSNumber, (0...100).contains(n.doubleValue) {
                return n.doubleValue
            }
        }
        return nil
    }

    static func read() -> Double? {
        var peak: Double?
        var visited = Set<UInt64>()
        for name in ["IOAccelerator", "AGXAccelerator"] {
            var iterator: io_iterator_t = 0
            guard IOServiceGetMatchingServices(kIOMainPortDefault, IOServiceMatching(name), &iterator) == KERN_SUCCESS else { continue }
            defer { IOObjectRelease(iterator) }
            while true {
                let gpu = IOIteratorNext(iterator)
                if gpu == 0 { break }
                defer { IOObjectRelease(gpu) }
                var id: UInt64 = 0
                if IORegistryEntryGetRegistryEntryID(gpu, &id) == KERN_SUCCESS && !visited.insert(id).inserted { continue }
                guard let raw = IORegistryEntryCreateCFProperty(gpu, "PerformanceStatistics" as CFString, kCFAllocatorDefault, 0)?.takeRetainedValue(),
                      let stats = raw as? [String: Any], let value = percent(stats) else { continue }
                peak = max(peak ?? 0, value)
            }
        }
        return peak
    }
}

// Timestamp history only. Never retain a screen buffer beyond its callback.
final class FrameClock {
    private var times = [Double]()
    private var arrival = 0.0
    private let lock = NSLock()

    func note(_ timestamp: Double, receivedAt: Double? = nil) {
        guard timestamp.isFinite else { return }
        lock.lock()
        defer { lock.unlock() }
        if let last = times.last {
            if timestamp <= last { return }
            if timestamp - last > 1.5 { times.removeAll(keepingCapacity: true) }
        }
        arrival = receivedAt ?? timestamp
        times.append(timestamp)
        if times.count > 2048 { times.removeFirst(1024) }
        while times.count > 2 && timestamp - times[1] > 1 { times.removeFirst() }
    }

    func fps(at now: Double) -> Double? {
        lock.lock()
        defer { lock.unlock() }
        guard times.count >= 2, let first = times.first, let last = times.last,
              now - arrival <= 1.5, last > first else { return nil }
        return Double(times.count - 1) / (last - first)
    }
}

final class WindowStream: NSObject, SCStreamOutput, SCStreamDelegate {
    let clock = FrameClock()
    let queue = DispatchQueue(label: "FrameGauge.screen", qos: .userInitiated)
    private var stream: SCStream?
    var failed: (() -> Void)?

    func start(_ window: SCWindow) async throws {
        let config = SCStreamConfiguration()
        config.width = 64
        config.height = 64
        config.showsCursor = false
        config.capturesAudio = false
        config.minimumFrameInterval = .zero
        config.queueDepth = 3
        let filter = SCContentFilter(desktopIndependentWindow: window)
        let source = SCStream(filter: filter, configuration: config, delegate: self)
        try source.addStreamOutput(self, type: .screen, sampleHandlerQueue: queue)
        stream = source
        try await source.startCapture()
    }

    func stop() async {
        if let source = stream { try? await source.stopCapture() }
        stream = nil
    }

    func stream(_ stream: SCStream, didStopWithError error: Error) {
        DispatchQueue.main.async { [weak self] in self?.failed?() }
    }

    func stream(_ stream: SCStream, didOutputSampleBuffer buffer: CMSampleBuffer, of type: SCStreamOutputType) {
        guard type == .screen, buffer.isValid,
              let attachments = CMSampleBufferGetSampleAttachmentsArray(buffer, createIfNecessary: false) as? [[SCStreamFrameInfo: Any]],
              let raw = attachments.first?[.status] as? Int, SCFrameStatus(rawValue: raw) == .complete else { return }
        // Measure intervals from the stream, but staleness on a local monotonic clock.
        clock.note(buffer.presentationTimeStamp.seconds, receivedAt: ProcessInfo.processInfo.systemUptime)
    }
}

func testMetrics() {
    var cpu = CPUCounter()
    precondition(cpu.update([10, 10, 0, 0]) == nil)
    precondition(cpu.update([30, 15, 75, 0]) == 25)
    precondition(cpu.update([30, 15, 75, 0]) == nil)
    precondition(GPUCounter.percent(["Device Utilization %": 0]) == 0)
    precondition(GPUCounter.percent(["GPU Activity(%)": 90]) == 90)
    precondition(GPUCounter.percent(["Device Utilization %": 150]) == nil)
    precondition(GPUCounter.percent([:]) == nil)
    let clock = FrameClock()
    precondition(clock.fps(at: 0) == nil)
    for i in 0...480 { clock.note(Double(i) / 120) }
    clock.note(4)
    clock.note(.nan)
    precondition(abs((clock.fps(at: 4) ?? 0) - 120) < 0.01)
    precondition(clock.fps(at: 6) == nil)
    clock.note(6)
    precondition(clock.fps(at: 6) == nil)
    clock.note(6.05)
    precondition(abs((clock.fps(at: 6.05) ?? 0) - 20) < 0.01)
    clock.note(6.1, receivedAt: 100)
    precondition(abs((clock.fps(at: 100.1) ?? 0) - 20) < 0.01)
    precondition(clock.fps(at: 102) == nil)
    var real = CPUCounter()
    _ = real.read()
    Thread.sleep(forTimeInterval: 0.25)
    guard let busy = real.read(), (0...100).contains(busy) else { fatalError("host_statistics") }
    print("Metrics passed. CPU \(busy)%, GPU \(String(describing: GPUCounter.read()))")
}
