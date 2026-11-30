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

/// Endpoint, model, and language configuration for Deepgram speech-to-text.
public struct DeepgramConfig: Sendable, Equatable {
    public var endpoint: URL
    public var model: String
    public var language: String
    public var smartFormat: Bool
    public var removeFillers: Bool
    public var paragraphs: Bool
    public var dictationCommands: Bool

    public init(
        endpoint: URL = URL(string: "https://api.deepgram.com")!,
        model: String = "nova-3",
        language: String = "multi",
        smartFormat: Bool = true,
        removeFillers: Bool = true,
        paragraphs: Bool = false,
        dictationCommands: Bool = false
    ) {
        self.endpoint = endpoint
        self.model = model
        self.language = language
        self.smartFormat = smartFormat
        self.removeFillers = removeFillers
        self.paragraphs = paragraphs
        self.dictationCommands = dictationCommands
    }

    /// Builds the `/v1/listen` URL for batch REST transcription.
    public func listenURL(keyterms: [String] = []) -> URL {
        var components = URLComponents(url: endpoint.appendingPathComponent("v1/listen"), resolvingAgainstBaseURL: false)!
        var items: [URLQueryItem] = [
            URLQueryItem(name: "model", value: model),
            URLQueryItem(name: "smart_format", value: smartFormat ? "true" : "false"),
            URLQueryItem(name: "punctuate", value: "true"),
            URLQueryItem(name: "filler_words", value: removeFillers ? "false" : "true"),
        ]
        if paragraphs {
            items.append(URLQueryItem(name: "paragraphs", value: "true"))
        }
        if dictationCommands {
            items.append(URLQueryItem(name: "dictation", value: "true"))
        }
        if !language.isEmpty {
            items.append(URLQueryItem(name: "language", value: language))
        }
        // Nova-3 supports keyterm prompting (`keyterm=...`); keep URL well under limits.
        if model.lowercased().hasPrefix("nova-3") {
            for term in keyterms.prefix(40) {
                items.append(URLQueryItem(name: "keyterm", value: term))
            }
        }
        components.queryItems = items
        return components.url ?? endpoint.appendingPathComponent("v1/listen")
    }

    /// Builds the `wss://.../v1/listen` URL for live WebSocket streaming (16kHz mono linear16).
    public func liveWebSocketURL(sampleRate: Int = 16_000, keyterms: [String] = []) -> URL {
        var components = URLComponents(url: endpoint.appendingPathComponent("v1/listen"), resolvingAgainstBaseURL: false)!
        components.scheme = (endpoint.scheme?.lowercased() == "http") ? "ws" : "wss"
        var items: [URLQueryItem] = [
            URLQueryItem(name: "model", value: model),
            URLQueryItem(name: "smart_format", value: smartFormat ? "true" : "false"),
            URLQueryItem(name: "punctuate", value: "true"),
            URLQueryItem(name: "filler_words", value: removeFillers ? "false" : "true"),
            URLQueryItem(name: "interim_results", value: "true"),
            URLQueryItem(name: "encoding", value: "linear16"),
            URLQueryItem(name: "sample_rate", value: String(sampleRate)),
            URLQueryItem(name: "channels", value: "1"),
        ]
        if dictationCommands {
            items.append(URLQueryItem(name: "dictation", value: "true"))
        }
        if !language.isEmpty {
            items.append(URLQueryItem(name: "language", value: language))
        }
        if model.lowercased().hasPrefix("nova-3") {
            for term in keyterms.prefix(40) {
                items.append(URLQueryItem(name: "keyterm", value: term))
            }
        }
        components.queryItems = items
        return components.url!
    }
}

/// Low-level Deepgram REST client for pre-recorded transcription and key validation.
public actor DeepgramClient {
    private let session: URLSession
    private let apiKey: @Sendable () -> String?

    public init(apiKey: @escaping @Sendable () -> String?) {
        let config = URLSessionConfiguration.ephemeral
        config.waitsForConnectivity = false
        config.timeoutIntervalForResource = 600
        self.session = URLSession(configuration: config)
        self.apiKey = apiKey
    }

    /// Validates a Deepgram API key against `/v1/projects`.
    public func validateKey(endpoint: URL = URL(string: "https://api.deepgram.com")!) async -> GeminiClient.KeyCheck {
        guard let key = apiKey(), !key.isEmpty else {
            return .rejected("API key is empty")
        }
        var request = URLRequest(url: endpoint.appendingPathComponent("v1/projects"))
        request.timeoutInterval = 10
        request.setValue("Token \(key)", forHTTPHeaderField: "Authorization")
        guard let (data, response) = try? await session.data(for: request),
              let http = response as? HTTPURLResponse else {
            return .unreachable
        }
        switch http.statusCode {
        case 200:
            return .valid
        case 401, 403:
            return .rejected(Self.errorMessage(from: data))
        case 500...599:
            return .unreachable
        default:
            return .rejected(Self.errorMessage(from: data))
        }
    }

    /// Uploads FLAC (or WAV) audio to Deepgram `/v1/listen` and returns the transcript text.
    public func transcribe(
        audioData: Data,
        contentType: String = "audio/flac",
        config: DeepgramConfig,
        keyterms: [String] = [],
        deadline: TimeInterval
    ) async throws -> String {
        guard let key = apiKey(), !key.isEmpty else {
            throw TranscriptionError.auth
        }

        let url = config.listenURL(keyterms: keyterms)
        var request = URLRequest(url: url)
        request.httpMethod = "POST"
        request.timeoutInterval = max(10, deadline)
        request.setValue("Token \(key)", forHTTPHeaderField: "Authorization")
        request.setValue(contentType, forHTTPHeaderField: "Content-Type")
        request.httpBody = audioData

        let data: Data
        let response: URLResponse
        do {
            (data, response) = try await session.data(for: request)
        } catch let error as URLError {
            switch error.code {
            case .notConnectedToInternet, .networkConnectionLost, .dataNotAllowed, .internationalRoamingOff:
                throw TranscriptionError.offline
            case .timedOut:
                throw TranscriptionError.timeout
            default:
                throw TranscriptionError.network(error.localizedDescription)
            }
        } catch {
            throw TranscriptionError.network(error.localizedDescription)
        }

        guard let http = response as? HTTPURLResponse else {
            throw TranscriptionError.network("Non-HTTP response from Deepgram")
        }

        switch http.statusCode {
        case 200...299:
            return try Self.parseTranscript(from: data)
        case 400:
            throw TranscriptionError.badRequest(Self.errorMessage(from: data) ?? "HTTP 400")
        case 401:
            throw TranscriptionError.auth
        case 402:
            throw TranscriptionError.rateLimitedDaily
        case 403, 404:
            throw TranscriptionError.modelUnavailable(model: config.model, detail: Self.errorMessage(from: data))
        case 429:
            throw TranscriptionError.rateLimitedTransient
        default:
            let msg = Self.errorMessage(from: data) ?? "HTTP \(http.statusCode)"
            throw TranscriptionError.network("Deepgram HTTP \(http.statusCode): \(msg)")
        }
    }

    // MARK: - Response parsing

    public static func parseTranscript(from data: Data) throws -> String {
        struct Response: Decodable {
            struct Results: Decodable {
                struct Channel: Decodable {
                    struct Alternative: Decodable {
                        let transcript: String?
                    }
                    let alternatives: [Alternative]?
                }
                let channels: [Channel]?
            }
            let results: Results?
        }

        let decoded: Response
        do {
            decoded = try JSONDecoder().decode(Response.self, from: data)
        } catch {
            throw TranscriptionError.network("Invalid Deepgram JSON response")
        }
        return decoded.results?.channels?.first?.alternatives?.first?.transcript ?? ""
    }

    public static func errorMessage(from data: Data) -> String? {
        struct ErrPayload: Decodable {
            let err_msg: String?
            let message: String?
            let err_code: String?
        }
        guard let payload = try? JSONDecoder().decode(ErrPayload.self, from: data) else { return nil }
        return payload.err_msg ?? payload.message ?? payload.err_code
    }
}
