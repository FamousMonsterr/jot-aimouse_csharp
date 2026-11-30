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

/// Deepgram Nova-3 batch transcription pipeline.
///
///   CAF → FLAC → Deepgram `/v1/listen` (Nova-3, smart_format, multi-language / Russian, keyterms)
///       → ReplacementEngine → inserted text.
///
/// Shares Jot's crash-safe CAF recording, FLAC compression, dictionary rules,
/// offline retry queue, and never-lose-words guarantees.
public struct DeepgramTranscriptionService: TranscriptionServicing {
    private let client: DeepgramClient
    private let settings: SettingsStore
    private let languageOverrideProvider: @Sendable () -> String?

    public init(
        client: DeepgramClient,
        settings: SettingsStore = SettingsStore(),
        languageOverrideProvider: @escaping @Sendable () -> String? = { nil }
    ) {
        self.client = client
        self.settings = settings
        self.languageOverrideProvider = languageOverrideProvider
    }

    public func transcribe(audioURL: URL, durationSeconds: Double, context: DictationContext) async throws -> TranscriptionResult {
        var config = settings.deepgramConfig
        if let override = languageOverrideProvider(), !override.isEmpty {
            config.language = override
        }
        let flacURL = audioURL.deletingLastPathComponent().appendingPathComponent("audio.flac")

        let encoded = try FLACEncoder.encode(cafURL: audioURL, flacURL: flacURL)
        Log.transcription.info("Deepgram FLAC \(encoded.byteCount) bytes in \(Int(encoded.encodeSeconds * 1000))ms")
        let flacData = try Data(contentsOf: encoded.url)
        try? FileManager.default.removeItem(at: encoded.url)

        let vocabulary = DictionaryStore().sanitizedVocabulary()
        let deadline = TimeoutPolicy.overallDeadline(audioDuration: durationSeconds)

        var raw = try await transcribeWithRetry(
            flacData: flacData,
            config: config,
            vocabulary: vocabulary,
            deadline: deadline
        )
        var trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)

        if trimmed.isEmpty, durationSeconds >= 0.6 {
            Log.transcription.info("Deepgram empty transcript on \(String(format: "%.1f", durationSeconds))s audio — one re-send")
            raw = (try? await sendTranscribe(
                flacData: flacData,
                config: config,
                vocabulary: vocabulary,
                deadline: deadline
            )) ?? ""
            trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        }

        guard !trimmed.isEmpty else {
            throw TranscriptionError.emptyTranscript
        }

        let rules = DictionaryStore().replacementRules()
        let cleaned = ReplacementEngine.apply(rules, to: trimmed)
        return TranscriptionResult(
            rawTranscript: trimmed,
            cleanedTranscript: cleaned,
            modelID: "deepgram/\(config.model)/\(config.language)"
        )
    }

    private func sendTranscribe(
        flacData: Data,
        config: DeepgramConfig,
        vocabulary: [String],
        deadline: TimeInterval
    ) async throws -> String {
        do {
            return try await client.transcribe(
                audioData: flacData,
                contentType: "audio/flac",
                config: config,
                keyterms: vocabulary,
                deadline: deadline
            )
        } catch TranscriptionError.badRequest(let message) where !vocabulary.isEmpty {
            Log.transcription.warning("Deepgram rejected keyterms (\(message, privacy: .public)) — retrying without keyterms")
            return try await client.transcribe(
                audioData: flacData,
                contentType: "audio/flac",
                config: config,
                keyterms: [],
                deadline: deadline
            )
        }
    }

    private func transcribeWithRetry(
        flacData: Data,
        config: DeepgramConfig,
        vocabulary: [String],
        deadline: TimeInterval
    ) async throws -> String {
        do {
            return try await sendTranscribe(
                flacData: flacData,
                config: config,
                vocabulary: vocabulary,
                deadline: deadline
            )
        } catch let error as TranscriptionError {
            switch error {
            case .network, .timeout:
                Log.transcription.info("Deepgram retrying after \(String(describing: error), privacy: .public)")
                try await Task.sleep(nanoseconds: 500_000_000)
                return try await sendTranscribe(
                    flacData: flacData,
                    config: config,
                    vocabulary: vocabulary,
                    deadline: deadline
                )
            default:
                throw error
            }
        }
    }
}

/// Dispatches transcription requests to the currently selected provider (Deepgram or Gemini).
public struct ProviderTranscriptionService: TranscriptionServicing {
    private let deepgram: DeepgramTranscriptionService
    private let gemini: GeminiTranscriptionService
    private let settings: SettingsStore

    public init(
        deepgram: DeepgramTranscriptionService,
        gemini: GeminiTranscriptionService,
        settings: SettingsStore = SettingsStore()
    ) {
        self.deepgram = deepgram
        self.gemini = gemini
        self.settings = settings
    }

    public func transcribe(audioURL: URL, durationSeconds: Double, context: DictationContext) async throws -> TranscriptionResult {
        switch settings.transcriptionProvider {
        case .deepgram:
            return try await deepgram.transcribe(audioURL: audioURL, durationSeconds: durationSeconds, context: context)
        case .gemini:
            return try await gemini.transcribe(audioURL: audioURL, durationSeconds: durationSeconds, context: context)
        }
    }
}
