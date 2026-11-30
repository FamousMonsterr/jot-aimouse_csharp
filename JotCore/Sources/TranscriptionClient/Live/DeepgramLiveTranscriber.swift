// Copyright 2026 Google LLC
// Modifications Copyright 2026 Jot-AiMouse contributors
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//     https://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

import Foundation

/// Live streaming WebSocket client for Deepgram Nova-3 (`/v1/listen`),
/// conforming to Jot's `LiveTranscribing` contract.
///
/// Key invariants:
/// - `enqueue(_:)` never blocks or awaits — PCM buffers into a lock-protected ring
///   until the WebSocket connects, then flushes in FIFO order.
/// - Emits interim + confirmed text into `partials` so Jot's HUD pill updates in real time.
/// - On `finish(deadline:framesWritten:)`, drains pending PCM, sends `Finalize` + `CloseStream`,
///   and verifies byte reconciliation (`acceptedBytes == framesWritten * 2`). If anything
///   dropped or timed out, returns `nil` so `DictationCoordinator` seamlessly uploads the
///   crash-safe CAF/FLAC file instead.
public final class DeepgramLiveTranscriber: LiveTranscribing, @unchecked Sendable {
    private let config: DeepgramConfig
    private let apiKey: String
    private let sampleRate: Int
    private let keyterms: [String]
    private let replacementRules: @Sendable () -> [ReplacementEngine.Rule]
    private let stats: LiveStats

    private let stateLock = NSLock()
    private var pendingChunks: [Data] = []
    private var pendingBytes: Int = 0
    private var droppedAny = false
    private var acceptedBytes: Int64 = 0
    private var started = false
    private var closed = false
    private var finishing = false

    private let maxBufferedBytes = 16_000 * 2 * 10 // ~10s safety cap

    private var urlSession: URLSession?
    private var socket: URLSessionWebSocketTask?
    private var sendLoopTask: Task<Void, Never>?
    private var recvLoopTask: Task<Void, Never>?

    private var finalizedSegments: [String] = []
    private var currentInterim: String = ""
    private var receiveDoneContinuation: CheckedContinuation<Void, Never>?
    private var receiveFinished = false
    private var fatalError: String?

    private let partialContinuation: AsyncStream<String>.Continuation
    public let partials: AsyncStream<String>

    public init(
        apiKey: String,
        config: DeepgramConfig,
        sampleRate: Int = 16_000,
        keyterms: [String] = [],
        replacementRules: @escaping @Sendable () -> [ReplacementEngine.Rule],
        stats: LiveStats = LiveStats()
    ) {
        self.apiKey = apiKey
        self.config = config
        self.sampleRate = sampleRate
        self.keyterms = keyterms
        self.replacementRules = replacementRules
        self.stats = stats

        var cont: AsyncStream<String>.Continuation!
        self.partials = AsyncStream<String> { cont = $0 }
        self.partialContinuation = cont
    }

    public func begin() async throws {
        guard !apiKey.isEmpty else {
            stats.recordFallback(.neverOpened)
            throw TranscriptionError.auth
        }

        let url = config.liveWebSocketURL(sampleRate: sampleRate, keyterms: keyterms)
        var request = URLRequest(url: url)
        request.timeoutInterval = TimeoutPolicy.connect
        request.setValue("Token \(apiKey)", forHTTPHeaderField: "Authorization")

        let sessionConfig = URLSessionConfiguration.ephemeral
        sessionConfig.waitsForConnectivity = false
        let session = URLSession(configuration: sessionConfig)
        let task = session.webSocketTask(with: request)
        task.maximumMessageSize = 4 * 1024 * 1024

        let shouldProceed: Bool = withLock {
            if closed { return false }
            urlSession = session
            socket = task
            return true
        }
        guard shouldProceed else { return }

        task.resume()

        // Verify the handshake succeeds by sending a ping before marking started.
        do {
            try await withCheckedThrowingContinuation { (cont: CheckedContinuation<Void, Error>) in
                task.sendPing { error in
                    if let error {
                        cont.resume(throwing: error)
                    } else {
                        cont.resume()
                    }
                }
            }
        } catch {
            stats.recordFallback(.neverOpened)
            await abort()
            throw error
        }

        withLock { started = true }

        recvLoopTask = Task { [weak self] in
            await self?.runReceiveLoop(task: task)
        }
        sendLoopTask = Task { [weak self] in
            await self?.runSendLoop(task: task)
        }
    }

    public nonisolated func enqueue(_ pcm: Data) {
        guard !pcm.isEmpty else { return }
        stateLock.lock()
        defer { stateLock.unlock() }
        guard !closed else { return }
        if pendingBytes + pcm.count > maxBufferedBytes {
            droppedAny = true
            return
        }
        pendingChunks.append(pcm)
        pendingBytes += pcm.count
    }

    public func finish(deadline: TimeInterval, framesWritten: Int64) async -> TranscriptionResult? {
        let (isStarted, alreadyDropped, task) = withLock { () -> (Bool, Bool, URLSessionWebSocketTask?) in
            finishing = true
            return (started, droppedAny, socket)
        }
        guard isStarted, !alreadyDropped, let task else {
            stats.recordFallback(alreadyDropped ? .truncated : .neverOpened)
            await abort()
            return nil
        }

        // Wait briefly for sendLoop to drain all queued audio chunks before CloseStream.
        let drainDeadline = Date().addingTimeInterval(min(deadline * 0.5, 2.5))
        while Date() < drainDeadline {
            let empty = withLock { pendingChunks.isEmpty || closed || fatalError != nil }
            if empty { break }
            try? await Task.sleep(nanoseconds: 15_000_000)
        }

        let preCloseError = withLock { fatalError }
        if let preCloseError {
            Log.transcription.info("Deepgram live failed before close: \(preCloseError, privacy: .public)")
            stats.recordFallback(.droppedMidSession)
            await abort()
            return nil
        }

        // Ask Deepgram to flush pending audio and cleanly close the stream.
        try? await task.send(.string(#"{"type":"Finalize"}"#))
        try? await task.send(.string(#"{"type":"CloseStream"}"#))

        // Wait for receive loop to observe clean EOF or timeout.
        await waitForReceiveDone(timeout: deadline)

        let snapshot = withLock { () -> (String, Int64, Bool, String?) in
            let combined = finalizedSegments
                .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
                .filter { !$0.isEmpty }
                .joined(separator: " ")
            return (combined, acceptedBytes, droppedAny, fatalError)
        }

        await abort()

        if snapshot.2 {
            stats.recordFallback(.truncated)
            return nil
        }
        if let err = snapshot.3 {
            Log.transcription.info("Deepgram live error during finish: \(err, privacy: .public)")
            stats.recordFallback(.droppedMidSession)
            return nil
        }

        let expectedBytes = framesWritten * 2
        guard snapshot.1 == expectedBytes else {
            Log.transcription.info("Deepgram live byte mismatch: sent \(snapshot.1) of \(expectedBytes) — falling back to upload")
            stats.recordFallback(.truncated)
            return nil
        }

        let finalText = snapshot.0.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !finalText.isEmpty else {
            stats.recordFallback(.noFinal)
            return nil
        }

        stats.recordSuccess()
        let cleaned = ReplacementEngine.apply(replacementRules(), to: finalText)
        return TranscriptionResult(
            rawTranscript: finalText,
            cleanedTranscript: cleaned,
            modelID: "deepgram/\(config.model)-live/\(config.language)"
        )
    }

    public func abort() async {
        let (task, session, sendTask, recvTask, waiter) = withLock { () -> (
            URLSessionWebSocketTask?, URLSession?, Task<Void, Never>?, Task<Void, Never>?, CheckedContinuation<Void, Never>?
        ) in
            if closed { return (nil, nil, nil, nil, nil) }
            closed = true
            receiveFinished = true
            let t = socket; socket = nil
            let s = urlSession; urlSession = nil
            let st = sendLoopTask; sendLoopTask = nil
            let rt = recvLoopTask; recvLoopTask = nil
            let w = receiveDoneContinuation; receiveDoneContinuation = nil
            pendingChunks.removeAll()
            pendingBytes = 0
            return (t, s, st, rt, w)
        }
        sendTask?.cancel()
        recvTask?.cancel()
        task?.cancel(with: .normalClosure, reason: nil)
        session?.invalidateAndCancel()
        partialContinuation.finish()
        waiter?.resume()
    }

    // MARK: - Internal loops

    private func runSendLoop(task: URLSessionWebSocketTask) async {
        while !Task.isCancelled {
            let chunk: Data? = withLock {
                if closed { return nil }
                guard !pendingChunks.isEmpty else { return nil }
                let next = pendingChunks.removeFirst()
                pendingBytes -= next.count
                return next
            }

            if let chunk {
                do {
                    try await task.send(.data(chunk))
                    withLock { acceptedBytes += Int64(chunk.count) }
                } catch {
                    withLock { fatalError = error.localizedDescription }
                    return
                }
            } else {
                let done = withLock { closed || (finishing && pendingChunks.isEmpty) }
                if done { return }
                try? await Task.sleep(nanoseconds: 15_000_000)
            }
        }
    }

    private func runReceiveLoop(task: URLSessionWebSocketTask) async {
        defer { signalReceiveDone() }
        while !Task.isCancelled {
            do {
                let message = try await task.receive()
                switch message {
                case .string(let text):
                    handleServerJSON(Data(text.utf8))
                case .data(let data):
                    handleServerJSON(data)
                @unknown default:
                    break
                }
            } catch {
                let isFinishing = withLock { finishing || closed }
                if !isFinishing {
                    withLock { fatalError = error.localizedDescription }
                }
                return
            }
        }
    }

    private func handleServerJSON(_ data: Data) {
        struct StreamMessage: Decodable {
            struct Channel: Decodable {
                struct Alternative: Decodable {
                    let transcript: String?
                }
                let alternatives: [Alternative]?
            }
            let type: String?
            let is_final: Bool?
            let from_finalize: Bool?
            let channel: Channel?
        }

        guard let msg = try? JSONDecoder().decode(StreamMessage.self, from: data) else { return }
        guard msg.type == "Results" else { return }

        let piece = msg.channel?.alternatives?.first?.transcript?
            .trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        let isFinal = msg.is_final ?? false

        let liveDisplay: String = withLock {
            if isFinal {
                if !piece.isEmpty {
                    finalizedSegments.append(piece)
                }
                currentInterim = ""
            } else {
                currentInterim = piece
            }
            var parts = finalizedSegments
            if !currentInterim.isEmpty {
                parts.append(currentInterim)
            }
            return parts.joined(separator: " ")
        }

        if !liveDisplay.isEmpty {
            partialContinuation.yield(liveDisplay)
        }

        if msg.from_finalize == true {
            signalReceiveDone()
        }
    }

    private func waitForReceiveDone(timeout: TimeInterval) async {
        await withCheckedContinuation { (cont: CheckedContinuation<Void, Never>) in
            var immediate = false
            stateLock.lock()
            if receiveFinished || closed {
                immediate = true
            } else {
                receiveDoneContinuation = cont
            }
            stateLock.unlock()
            if immediate {
                cont.resume()
                return
            }
            DispatchQueue.global(qos: .userInitiated).asyncAfter(deadline: .now() + timeout) { [weak self] in
                self?.signalReceiveDone()
            }
        }
    }

    private func signalReceiveDone() {
        let waiter: CheckedContinuation<Void, Never>? = withLock {
            receiveFinished = true
            let w = receiveDoneContinuation
            receiveDoneContinuation = nil
            return w
        }
        waiter?.resume()
    }

    private func withLock<T>(_ body: () -> T) -> T {
        stateLock.lock()
        defer { stateLock.unlock() }
        return body()
    }
}
