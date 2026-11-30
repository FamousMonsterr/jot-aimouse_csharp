// Copyright 2026 Jot-AiMouse contributors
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

import Accelerate
import AVFoundation
import Foundation

/// `AudioCapturing` implementation that records directly from an AiMouse M108L /
/// MicLink Bluetooth voice mouse's built-in microphone (IMA ADPCM → 16 kHz Int16 PCM).
///
/// Writes the exact same crash-safe 16 kHz mono Int16 CAF file as `AudioCaptureEngine`
/// and feeds `pcmSink` for live Deepgram Nova-3 streaming, allowing dictation even on
/// desktop Macs (Mac mini / Mac Studio) with no built-in microphone.
public final class AiMouseAudioCapture: AudioCapturing {
    public var onLevel: ((Float) -> Void)?
    public var onDeviceChange: ((String) -> Void)?
    public var onWriteFailure: (() -> Void)?
    public var onEngineDied: ((String) -> Void)?

    private let mouseEngine: AiMouseHIDEngine
    private let targetFormat = AVAudioFormat(
        commonFormat: .pcmFormatInt16,
        sampleRate: 16_000,
        channels: 1,
        interleaved: true
    )!

    private let queue = DispatchQueue(label: "com.famousmonsterr.jot-aimouse.mouse-audio", qos: .userInitiated)
    private let stateLock = NSLock()

    private var writer: CAFWriter?
    private var pcmSink: (@Sendable (Data) -> Void)?
    private var framesWritten: Int64 = 0
    private var peakLevel: Float = 0
    private var meteringDidRun = false
    private var stopped = false
    private var consecutiveWriteFailures = 0
    private var writeFailureReported = false
    private var token: UUID?
    private var previousSampleForUpsample: Int16?

    public init(mouseEngine: AiMouseHIDEngine) {
        self.mouseEngine = mouseEngine
    }

    public func start(writingTo url: URL, pcmSink: (@Sendable (Data) -> Void)?) throws {
        guard mouseEngine.isConnected else {
            throw AudioCaptureEngine.CaptureError.noInputDevice
        }

        stateLock.lock()
        self.pcmSink = pcmSink
        self.framesWritten = 0
        self.peakLevel = 0
        self.meteringDidRun = false
        self.stopped = false
        self.consecutiveWriteFailures = 0
        self.writeFailureReported = false
        self.previousSampleForUpsample = nil
        stateLock.unlock()

        writer = try CAFWriter(url: url, format: targetFormat)

        let id = UUID()
        token = id
        mouseEngine.setAudioConsumer(id: id) { [weak self] samples, sampleRateHz in
            self?.ingest(samples: samples, sampleRateHz: sampleRateHz)
        }
        mouseEngine.openMouseMicrophone()
        Log.aiMouse.info("AiMouseAudioCapture: recording from AI Mouse built-in mic (auto 8k/16k → 16kHz)")
    }

    public func stop() async -> AudioCaptureResult {
        let alreadyStopped: Bool = withStateLock {
            if stopped { return true }
            stopped = true
            return false
        }

        if !alreadyStopped {
            mouseEngine.closeMouseMicrophone()
            // Brief settle window so the final in-flight BLE/HID audio frames land.
            try? await Task.sleep(nanoseconds: 120_000_000)
            if let token {
                mouseEngine.clearAudioConsumer(id: token)
                self.token = nil
            }
            queue.sync {}
            withStateLock { pcmSink = nil }
            writer?.close()
            writer = nil
        }

        let (frames, peak, metered) = withStateLock {
            (framesWritten, peakLevel, meteringDidRun)
        }
        return AudioCaptureResult(
            framesWritten: frames,
            durationSeconds: Double(frames) / targetFormat.sampleRate,
            gapMarkers: [],
            peakLevel: peak,
            writtenPeakLevel: peak,
            peakIsTrustworthy: metered
        )
    }

    private func ingest(samples: [Int16], sampleRateHz: Int) {
        guard !samples.isEmpty else { return }

        queue.async { [weak self] in
            guard let self, let writer = self.writer else { return }
            let isStopped = self.withStateLock { self.stopped }
            guard !isStopped else { return }

            // Upsample 8 kHz → 16 kHz by linear interpolation with cross-packet continuity.
            let pcm16k: [Int16]
            if sampleRateHz <= 9_000 {
                var up = [Int16]()
                up.reserveCapacity(samples.count * 2)
                var prev = self.previousSampleForUpsample ?? samples[0]
                for sample in samples {
                    let mid = Int16((Int32(prev) + Int32(sample)) / 2)
                    up.append(mid)
                    up.append(sample)
                    prev = sample
                }
                self.previousSampleForUpsample = prev
                pcm16k = up
            } else {
                pcm16k = samples
            }

            let count = pcm16k.count
            guard let buffer = AVAudioPCMBuffer(
                pcmFormat: self.targetFormat,
                frameCapacity: AVAudioFrameCount(count)
            ) else { return }
            buffer.frameLength = AVAudioFrameCount(count)

            if let dst = buffer.int16ChannelData?[0] {
                pcm16k.withUnsafeBufferPointer { src in
                    if let base = src.baseAddress {
                        dst.update(from: base, count: count)
                    }
                }
            }

            if let rms = AudioCaptureEngine.meanSquareRoot(of: buffer) {
                let level = AudioLevelCurve.level(fromRMS: rms)
                self.withStateLock {
                    self.peakLevel = max(self.peakLevel, level)
                    self.meteringDidRun = true
                }
                self.onLevel?(level)
            }

            do {
                try writer.write(buffer)
                self.withStateLock {
                    self.framesWritten += Int64(count)
                    self.consecutiveWriteFailures = 0
                }
                if let sink = self.withStateLock({ self.pcmSink }),
                   let bytes = AudioCaptureEngine.pcmBytes(from: buffer) {
                    sink(bytes)
                }
            } catch {
                Log.aiMouse.error("AiMouseAudioCapture: CAF write failed: \(error)")
                let shouldReport: Bool = self.withStateLock {
                    self.consecutiveWriteFailures += 1
                    let trigger = self.consecutiveWriteFailures >= 15 && !self.writeFailureReported
                    if trigger { self.writeFailureReported = true }
                    return trigger
                }
                if shouldReport {
                    self.onWriteFailure?()
                }
            }
        }
    }

    private func withStateLock<T>(_ body: () -> T) -> T {
        stateLock.lock()
        defer { stateLock.unlock() }
        return body()
    }
}
