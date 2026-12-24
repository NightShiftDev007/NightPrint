import Foundation

extension OfficeInstaller {
    enum Mirror: String, CaseIterable, Sendable {
        case official = "官方自动分配"
        case tsinghua = "清华大学"
        case bfsu = "北京外国语大学"
        case nju = "南京大学"

        var url: URL {
            let base: String
            switch self {
            case .official: return OfficeInstaller.source
            case .tsinghua: base = "https://mirrors.tuna.tsinghua.edu.cn/libreoffice"
            case .bfsu: base = "https://mirrors.bfsu.edu.cn/libreoffice"
            case .nju: base = "https://mirrors.nju.edu.cn/tdf"
            }
            return URL(string: "\(base)/libreoffice/stable/\(version)/mac/\(relative)")!
        }

        static func order(_ preferred: Mirror?) -> [Mirror] {
            let local = Locale.current.region?.identifier == "CN"
            let first = preferred ?? (local ? .tsinghua : .official)
            return [first] + [Mirror.tsinghua, .bfsu, .nju, .official].filter { $0 != first }
        }
    }

    // Use a session delegate so the UI receives actual data callbacks even when the
    // server doesn't send a Content-Length. The consumer writes chunks in order.
    private final class Receiver: NSObject, URLSessionDataDelegate, @unchecked Sendable {
        let events: AsyncThrowingStream<Data, Error>.Continuation
        init(_ events: AsyncThrowingStream<Data, Error>.Continuation) { self.events = events }

        func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                        newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
            completionHandler(request.url?.scheme == "https" ? request : nil)
        }
        func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive response: URLResponse,
                        completionHandler: @escaping (URLSession.ResponseDisposition) -> Void) {
            guard let http = response as? HTTPURLResponse, http.statusCode == 200,
                  http.url?.scheme == "https", http.mimeType != "text/html",
                  http.expectedContentLength < 0 || http.expectedContentLength == expectedBytes else {
                events.finish(throwing: PrintIssue("镜像返回的文件不正确。"))
                completionHandler(.cancel)
                return
            }
            completionHandler(.allow)
        }
        func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive data: Data) {
            if !data.isEmpty { events.yield(data) }
        }
        func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
            events.finish(throwing: error)
        }
    }

    struct Meter {
        var lastByte: TimeInterval
        var lastReport: TimeInterval
        var bytes: Int64 = 0
        var reported: Int64 = 0
        var speed: Int64 = 0
        init(now: TimeInterval) { lastByte = now; lastReport = now }

        mutating func sample(_ count: Int, now: TimeInterval) throws -> Bool {
            if now - lastByte >= 15 { throw URLError(.timedOut) }
            if count > 0 {
                lastByte = now
                bytes += Int64(count)
                guard bytes <= expectedBytes else { throw PrintIssue("镜像文件过大。") }
            }
            let elapsed = now - lastReport
            guard elapsed >= 0.5 || (reported == 0 && bytes > 0) || bytes == expectedBytes else { return false }
            speed = Int64(Double(bytes - reported) / max(elapsed, 0.1))
            reported = bytes
            lastReport = now
            return true
        }
    }

    static func transfer(_ mirror: Mirror, to url: URL, attempt: Int,
                         update: @escaping @Sendable (Step) -> Void) async throws {
        let settings = URLSessionConfiguration.ephemeral
        settings.timeoutIntervalForRequest = 18
        settings.timeoutIntervalForResource = 1800
        settings.requestCachePolicy = .reloadIgnoringLocalCacheData
        let (events, continuation) = AsyncThrowingStream<Data, Error>.makeStream()
        let session = URLSession(configuration: settings, delegate: Receiver(continuation), delegateQueue: nil)
        let ticks = Task {
            while !Task.isCancelled {
                do { try await Task.sleep(nanoseconds: 1_000_000_000) } catch { return }
                continuation.yield(Data())
            }
        }
        defer { ticks.cancel(); session.invalidateAndCancel(); continuation.finish() }
        try Data().write(to: url, options: .withoutOverwriting)
        let file = try FileHandle(forWritingTo: url)
        defer { try? file.close() }
        var meter = Meter(now: ProcessInfo.processInfo.systemUptime)
        session.dataTask(with: mirror.url).resume()
        for try await chunk in events {
            try Task.checkCancellation()
            let now = ProcessInfo.processInfo.systemUptime
            let changed = try meter.sample(chunk.count, now: now)
            if !chunk.isEmpty { try file.write(contentsOf: chunk) }
            if changed {
                update(.download(mirror, attempt, meter.bytes, meter.speed, Int(now - meter.lastByte)))
            }
        }
        try Task.checkCancellation()
        guard meter.bytes == expectedBytes else { throw PrintIssue("下载未完成。") }
    }

    static func fetch(preferred: Mirror?, update: @escaping @Sendable (Step) -> Void,
                      attempt: (Mirror, URL, Int) async throws -> Void) async throws -> URL {
        let fm = FileManager.default
        var lastError = ""
        for (index, mirror) in Mirror.order(preferred).enumerated() {
            try Task.checkCancellation()
            let url = fm.temporaryDirectory.appendingPathComponent("NightPrint-\(UUID().uuidString).dmg")
            update(.download(mirror, index + 1, 0, 0, 0))
            do {
                try await attempt(mirror, url, index + 1)
                try Task.checkCancellation()
                update(.verify)
                try verify(url)
                return url
            } catch {
                try? fm.removeItem(at: url)
                try Task.checkCancellation()
                if error is CancellationError { throw error }
                if (error as NSError).domain == NSCocoaErrorDomain { throw error }
                lastError = "\(mirror.rawValue) · \(error.localizedDescription)"
            }
        }
        throw PrintIssue("可用下载源均未成功，请换网络重试或从官网安装。\n\(lastError)")
    }
}
