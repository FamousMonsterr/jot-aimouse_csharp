// Copyright 2026 Google LLC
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

public extension Notification.Name {
    /// Posted after any SettingsStore write and after Keychain API-key writes,
    /// with `object` = the key ("showIdleIndicator", "apiKey", …). Runtime
    /// surfaces that render a setting (pill, status line, hotkey engine) observe
    /// this so toggles take effect the moment they're flipped — never "on the
    /// next unrelated transition". (gateTrips bookkeeping is exempt: nothing
    /// renders it.)
    static let gtSettingDidChange = Notification.Name("com.ammaar.jot.setting-changed")

    /// Posted when the gate auto-disables the opt-in tone pass (3 trips in 24h)
    /// so the app can tell the user instead of silently dropping it. Native smart
    /// transcription is unaffected — the user loses an extra, not their words.
    static let gtSmartFormattingAutoDegraded = Notification.Name("com.ammaar.jot.auto-degraded")
}

/// UserDefaults-backed settings (M3 minimal; the Settings UI lands at M7).
/// Endpoint + model IDs are overridable because preview models get renamed.
public struct SettingsStore: Sendable {
    private static let defaults = UserDefaults.standard

    public init() {}

    private static func set(_ value: Any?, forKey key: String) {
        defaults.set(value, forKey: key)
        NotificationCenter.default.post(name: .gtSettingDidChange, object: key)
    }

    /// Single source of truth for endpoint-override validity — the Settings UI
    /// warning and the effective config MUST use the same predicate, or one of
    /// them lies about which endpoint is in use.
    public static func usableEndpointURL(_ raw: String?) -> URL? {
        guard let raw = raw?.trimmingCharacters(in: .whitespacesAndNewlines), !raw.isEmpty,
              let url = URL(string: raw),
              let scheme = url.scheme?.lowercased(), ["http", "https"].contains(scheme) else {
            return nil
        }
        return url
    }

    /// True once the user finished onboarding — a deliberate "I'll add it later"
    /// must not re-trap them in the wizard every launch.
    public var hasCompletedOnboarding: Bool {
        Self.defaults.bool(forKey: "hasCompletedOnboarding")
    }

    public func setHasCompletedOnboarding(_ done: Bool) {
        Self.set(done, forKey: "hasCompletedOnboarding")
    }

    public var geminiConfig: GeminiConfig {
        var config = GeminiConfig()
        if let url = Self.usableEndpointURL(Self.defaults.string(forKey: "endpointOverride")) {
            config.endpoint = url
        }
        if let model = Self.defaults.string(forKey: "transcribeModelOverride"), !model.isEmpty {
            config.transcribeModel = model
        }
        if let model = Self.defaults.string(forKey: "cleanupModelOverride"), !model.isEmpty {
            config.cleanupModel = model
        }
        return config
    }

    /// Double-tap the dictation key to lock hands-free. OFF by default: firm taps
    /// routinely exceed the hold threshold, misreading tap-tap as hold→finalize
    /// (dogfood). The timing-free gesture is Space-while-holding.
    public var doubleTapLockEnabled: Bool {
        Self.defaults.object(forKey: "doubleTapLock") as? Bool ?? false
    }

    public func setDoubleTapLock(_ enabled: Bool) {
        Self.set(enabled, forKey: "doubleTapLock")
    }

    /// Show the resting dot at the bottom of the screen when idle. Off = the pill
    /// only appears while dictating.
    public var showIdleIndicator: Bool {
        Self.defaults.object(forKey: "showIdleIndicator") as? Bool ?? true
    }

    public func setShowIdleIndicator(_ show: Bool) {
        Self.set(show, forKey: "showIdleIndicator")
    }

    public var soundsEnabled: Bool {
        Self.defaults.object(forKey: "soundsEnabled") as? Bool ?? true
    }

    public func setSoundsEnabled(_ enabled: Bool) {
        Self.set(enabled, forKey: "soundsEnabled")
    }

    public var hotkeyKey: HotkeyKey {
        (Self.defaults.string(forKey: "hotkeyKey")).flatMap(HotkeyKey.init(rawValue:)) ?? .fn
    }

    // MARK: - Formatting policy

    /// How a dictation gets formatted. Two independent flags rather than a
    /// three-valued enum, because all four combinations are meaningful — in
    /// particular (nativeSmart: false, cleanupPass: true) is the exact pipeline
    /// Jot shipped before native smart existed, and that is the configuration you
    /// want reachable if smart mode ever regresses server-side.
    public struct FormattingPolicy: Equatable, Sendable {
        public var nativeSmart: Bool
        public var cleanupPass: Bool

        public init(nativeSmart: Bool, cleanupPass: Bool) {
            self.nativeSmart = nativeSmart
            self.cleanupPass = cleanupPass
        }

        public var mode: GeminiClient.TranscriptionMode { nativeSmart ? .smart : .verbatim }
        /// The gate only has a real reference to compare against when a second
        /// model actually rewrote the text.
        public var runsValidationGate: Bool { cleanupPass }
    }

    public var formattingPolicy: FormattingPolicy {
        FormattingPolicy(
            nativeSmart: Self.defaults.object(forKey: "smartTranscription") as? Bool ?? true,
            cleanupPass: Self.defaults.object(forKey: "smartCleanupPass") as? Bool ?? false
        )
    }

    /// Native `mode: "smart"` — the default transcription path.
    public var smartTranscriptionEnabled: Bool {
        Self.defaults.object(forKey: "smartTranscription") as? Bool ?? true
    }

    public func setSmartTranscription(_ enabled: Bool) {
        Self.set(enabled, forKey: "smartTranscription")
    }

    /// The opt-in second pass through the cleanup model — this is what carries
    /// per-app tone. Off by default: it costs a round trip and sends the
    /// transcript text a second time.
    public var smartCleanupPassEnabled: Bool {
        Self.defaults.object(forKey: "smartCleanupPass") as? Bool ?? false
    }

    public func setSmartCleanupPass(_ enabled: Bool) {
        if enabled {
            // A deliberate re-enable is a clean slate. This moved here with the
            // gate counter: auto-degrade now switches THIS flag off, so leaving
            // the clear on setSmartFormatting would resurrect the bug where one
            // stale trip inside the old 24h window instantly re-degrades.
            Self.defaults.removeObject(forKey: "gateTrips")
        }
        Self.set(enabled, forKey: "smartCleanupPass")
    }

    /// Escape hatch back to the pre-native-smart transport.
    ///
    /// `/v1beta/interactions` is days old. For the cost of one settings row, a
    /// server-side regression in smart mode becomes something a user can switch
    /// off rather than something that needs a hotfix release. Smart formatting is
    /// unavailable on the legacy endpoint (`mode` returns an empty transcript
    /// there), so this necessarily means verbatim + the optional tone pass.
    /// Remove once native smart has a clean dogfood run.
    public var usesLegacyTranscribeEndpoint: Bool {
        Self.defaults.bool(forKey: "legacyTranscribeEndpoint")
    }

    public func setLegacyTranscribeEndpoint(_ enabled: Bool) {
        Self.set(enabled, forKey: "legacyTranscribeEndpoint")
    }

    public func setHotkeyKey(_ key: HotkeyKey) {
        Self.set(key.rawValue, forKey: "hotkeyKey")
    }

    /// Experimental: judge speech RELATIVE to the room instead of against fixed
    /// thresholds that assume a quiet one, and (once probed) let macOS suppress
    /// background voices. Off by default until dogfood data earns the flip.
    ///
    /// One key gates every behaviour in the noise work, so there is exactly one
    /// thing to turn on, one thing to turn off, and one thing to flip when the
    /// numbers are in. The measurements it would act on are recorded either way —
    /// `NoiseFloorEstimator` runs unconditionally.
    public var experimentalNoiseHandling: Bool {
        Self.defaults.bool(forKey: "experimentalNoiseHandling")
    }

    public func setExperimentalNoiseHandling(_ enabled: Bool) {
        Self.set(enabled, forKey: "experimentalNoiseHandling")
    }

    /// Stream audio to the Live API over a WebSocket and show words as they are
    /// spoken, instead of uploading the clip at key-up.
    ///
    /// Experimental and off by default. It is a genuinely different transport
    /// with a genuinely different failure surface — a socket can die mid-sentence
    /// where an upload either succeeds or does not — so it earns its way on by
    /// dogfooding, not by being the new default.
    ///
    /// Turning this on never risks words. The CAF is written exactly as before,
    /// and a live stream that ends any way other than cleanly is discarded in
    /// favour of the batch upload over that file.
    public var liveTranscription: Bool {
        Self.defaults.bool(forKey: "liveTranscription")
    }

    public func setLiveTranscription(_ enabled: Bool) {
        Self.set(enabled, forKey: "liveTranscription")
    }

    /// Live needs the interactions-era transport; the legacy escape hatch is a
    /// different endpoint entirely. Rather than let the two contradict each other
    /// silently, the hatch wins and live stands down.
    public var liveTranscriptionActive: Bool {
        liveTranscription && !usesLegacyTranscribeEndpoint
    }

    // Raw override values for the Settings UI — panes must not duplicate the
    // defaults keys (a rename would silently desync display from effect).
    public var endpointOverride: String? { Self.defaults.string(forKey: "endpointOverride") }
    public var transcribeModelOverride: String? { Self.defaults.string(forKey: "transcribeModelOverride") }
    public var cleanupModelOverride: String? { Self.defaults.string(forKey: "cleanupModelOverride") }

    public func setEndpointOverride(_ raw: String?) {
        Self.set(raw, forKey: "endpointOverride")
    }

    public func setTranscribeModelOverride(_ raw: String?) {
        Self.set(raw, forKey: "transcribeModelOverride")
    }

    public func setCleanupModelOverride(_ raw: String?) {
        Self.set(raw, forKey: "cleanupModelOverride")
    }

    /// Days to keep audio files (transcripts are kept until deleted). 0 = forever.
    public var audioRetentionDays: Int {
        Self.defaults.object(forKey: "audioRetentionDays") as? Int ?? 7
    }

    public func setAudioRetentionDays(_ days: Int) {
        Self.set(days, forKey: "audioRetentionDays")
    }

    /// Auto-degrade bookkeeping (F11): ≥3 gate trips in 24h ⇒ verbatim by default.
    public func recordGateTrip(now: Date = Date()) -> Int {
        var trips = (Self.defaults.array(forKey: "gateTrips") as? [Date]) ?? []
        trips = trips.filter { now.timeIntervalSince($0) < 86_400 }
        trips.append(now)
        Self.defaults.set(trips, forKey: "gateTrips")
        return trips.count
    }

    // MARK: - Transcription provider & Deepgram Nova-3

    public enum TranscriptionProvider: String, CaseIterable, Sendable, Identifiable {
        case deepgram
        case gemini
        public var id: String { rawValue }

        public var displayName: String {
            switch self {
            case .deepgram: return "Deepgram Nova-3 (40+ languages)"
            case .gemini: return "Google Gemini"
            }
        }
    }

    public struct DeepgramLanguagePreset: Identifiable, Hashable, Sendable {
        public let code: String
        public let label: String
        public var id: String { code }

        public static let all: [DeepgramLanguagePreset] = [
            .init(code: "multi", label: "Auto-detect (Russian / English / 40+ langs)"),
            .init(code: "ru", label: "Russian (Русский)"),
            .init(code: "en", label: "English"),
            .init(code: "uk", label: "Ukrainian (Українська)"),
            .init(code: "de", label: "German (Deutsch)"),
            .init(code: "fr", label: "French (Français)"),
            .init(code: "es", label: "Spanish (Español)"),
            .init(code: "it", label: "Italian (Italiano)"),
            .init(code: "pt", label: "Portuguese (Português)"),
            .init(code: "pl", label: "Polish (Polski)"),
            .init(code: "tr", label: "Turkish (Türkçe)"),
            .init(code: "ja", label: "Japanese (日本語)"),
            .init(code: "ko", label: "Korean (한국어)"),
            .init(code: "zh", label: "Chinese (中文)"),
            .init(code: "ar", label: "Arabic (العربية)"),
            .init(code: "hi", label: "Hindi (हिन्दी)"),
        ]
    }

    public var transcriptionProvider: TranscriptionProvider {
        Self.defaults.string(forKey: "transcriptionProvider")
            .flatMap(TranscriptionProvider.init(rawValue:)) ?? .deepgram
    }

    public func setTranscriptionProvider(_ provider: TranscriptionProvider) {
        Self.set(provider.rawValue, forKey: "transcriptionProvider")
    }

    public var deepgramModel: String {
        let val = Self.defaults.string(forKey: "deepgramModel")?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        return val.isEmpty ? "nova-3" : val
    }

    public func setDeepgramModel(_ model: String) {
        Self.set(model.trimmingCharacters(in: .whitespacesAndNewlines), forKey: "deepgramModel")
    }

    public var deepgramLanguage: String {
        let val = Self.defaults.string(forKey: "deepgramLanguage")?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        return val.isEmpty ? "multi" : val
    }

    public func setDeepgramLanguage(_ code: String) {
        Self.set(code.trimmingCharacters(in: .whitespacesAndNewlines), forKey: "deepgramLanguage")
    }

    public var deepgramSmartFormat: Bool {
        Self.defaults.object(forKey: "deepgramSmartFormat") as? Bool ?? true
    }

    public func setDeepgramSmartFormat(_ enabled: Bool) {
        Self.set(enabled, forKey: "deepgramSmartFormat")
    }

    public var deepgramRemoveFillers: Bool {
        Self.defaults.object(forKey: "deepgramRemoveFillers") as? Bool ?? true
    }

    public func setDeepgramRemoveFillers(_ enabled: Bool) {
        Self.set(enabled, forKey: "deepgramRemoveFillers")
    }

    public var deepgramParagraphs: Bool {
        Self.defaults.object(forKey: "deepgramParagraphs") as? Bool ?? false
    }

    public func setDeepgramParagraphs(_ enabled: Bool) {
        Self.set(enabled, forKey: "deepgramParagraphs")
    }

    public var deepgramDictationCommands: Bool {
        Self.defaults.object(forKey: "deepgramDictationCommands") as? Bool ?? false
    }

    public func setDeepgramDictationCommands(_ enabled: Bool) {
        Self.set(enabled, forKey: "deepgramDictationCommands")
    }

    public var deepgramLiveStreaming: Bool {
        Self.defaults.object(forKey: "deepgramLiveStreaming") as? Bool ?? true
    }

    public func setDeepgramLiveStreaming(_ enabled: Bool) {
        Self.set(enabled, forKey: "deepgramLiveStreaming")
    }

    public var deepgramEndpointOverride: String? {
        Self.defaults.string(forKey: "deepgramEndpointOverride")
    }

    public func setDeepgramEndpointOverride(_ raw: String?) {
        Self.set(raw, forKey: "deepgramEndpointOverride")
    }

    public var deepgramConfig: DeepgramConfig {
        DeepgramConfig(
            endpoint: Self.usableEndpointURL(deepgramEndpointOverride) ?? URL(string: "https://api.deepgram.com")!,
            model: deepgramModel,
            language: deepgramLanguage,
            smartFormat: deepgramSmartFormat,
            removeFillers: deepgramRemoveFillers,
            paragraphs: deepgramParagraphs,
            dictationCommands: deepgramDictationCommands
        )
    }

    /// Sync the physical LED indicator on AiMouse M108L with recording state.
    public var aiMouseLedSyncEnabled: Bool {
        Self.defaults.object(forKey: "aiMouseLedSyncEnabled") as? Bool ?? true
    }

    public func setAiMouseLedSyncEnabled(_ enabled: Bool) {
        Self.set(enabled, forKey: "aiMouseLedSyncEnabled")
    }

    /// Action for Double Click on Primary Voice Button (Key 1 — code 0x40).
    public var aiMousePrimaryDoubleClickAction: AiMouseButtonAction {
        Self.defaults.string(forKey: "aiMousePrimaryDoubleClickAction")
            .flatMap(AiMouseButtonAction.init(rawValue:)) ?? .pressEnter
    }

    public func setAiMousePrimaryDoubleClickAction(_ action: AiMouseButtonAction) {
        Self.set(action.rawValue, forKey: "aiMousePrimaryDoubleClickAction")
    }

    /// Action for Double Click on Secondary Button (Key 2 — code 0x41).
    public var aiMouseSecondaryDoubleClickAction: AiMouseButtonAction {
        Self.defaults.string(forKey: "aiMouseSecondaryDoubleClickAction")
            .flatMap(AiMouseButtonAction.init(rawValue:)) ?? .pasteLast
    }

    public func setAiMouseSecondaryDoubleClickAction(_ action: AiMouseButtonAction) {
        Self.set(action.rawValue, forKey: "aiMouseSecondaryDoubleClickAction")
    }

    /// Action for Side Buttons (Key 4 / Key 5).
    public var aiMouseSideButtonAction: AiMouseButtonAction {
        Self.defaults.string(forKey: "aiMouseSideButtonAction")
            .flatMap(AiMouseButtonAction.init(rawValue:)) ?? .pasteLast
    }

    public func setAiMouseSideButtonAction(_ action: AiMouseButtonAction) {
        Self.set(action.rawValue, forKey: "aiMouseSideButtonAction")
    }

    // MARK: - AI Mouse (VenFish / MicLink / AiMouse M108L)

    public enum AiMouseAudioSource: String, CaseIterable, Sendable, Identifiable {
        case systemMic
        case mouseMic
        public var id: String { rawValue }

        public var displayName: String {
            switch self {
            case .systemMic: return "Mac Microphone (Best quality)"
            case .mouseMic: return "AI Mouse Built-in Mic (Bluetooth ADPCM)"
            }
        }
    }

    public enum AiMouseButtonAction: String, CaseIterable, Sendable, Identifiable {
        case dictateHold
        case toggleHandsFree
        case dictateRussian
        case dictateEnglish
        case pressEnter
        case pasteLast
        case copySelection
        case cancel
        case disabled
        public var id: String { rawValue }

        public var displayName: String {
            switch self {
            case .dictateHold: return "Hold to Dictate"
            case .toggleHandsFree: return "Click to Start / Stop (Hands-Free)"
            case .dictateRussian: return "Hold to Dictate — Russian (RU)"
            case .dictateEnglish: return "Hold to Dictate — English (EN)"
            case .pressEnter: return "Send / Press Enter (⏎)"
            case .pasteLast: return "Paste Last Transcript"
            case .copySelection: return "Copy Selection (⌘C)"
            case .cancel: return "Cancel Dictation"
            case .disabled: return "Do Nothing"
            }
        }
    }

    /// Keyboard hotkey (fn / Option / etc.) is optional in this AI Mouse fork (OFF by default).
    public var keyboardHotkeyEnabled: Bool {
        Self.defaults.object(forKey: "keyboardHotkeyEnabled") as? Bool ?? false
    }

    public func setKeyboardHotkeyEnabled(_ enabled: Bool) {
        Self.set(enabled, forKey: "keyboardHotkeyEnabled")
    }

    public var aiMouseEnabled: Bool {
        Self.defaults.object(forKey: "aiMouseEnabled") as? Bool ?? true
    }

    public func setAiMouseEnabled(_ enabled: Bool) {
        Self.set(enabled, forKey: "aiMouseEnabled")
    }

    public var aiMouseAudioSource: AiMouseAudioSource {
        Self.defaults.string(forKey: "aiMouseAudioSource")
            .flatMap(AiMouseAudioSource.init(rawValue:)) ?? .systemMic
    }

    public func setAiMouseAudioSource(_ source: AiMouseAudioSource) {
        Self.set(source.rawValue, forKey: "aiMouseAudioSource")
    }

    /// Primary Voice button default: Click to Start / Stop (Hands-Free) OR Hold to Dictate.
    public var aiMousePrimaryButtonAction: AiMouseButtonAction {
        Self.defaults.string(forKey: "aiMousePrimaryButtonAction")
            .flatMap(AiMouseButtonAction.init(rawValue:)) ?? .toggleHandsFree
    }

    public func setAiMousePrimaryButtonAction(_ action: AiMouseButtonAction) {
        Self.set(action.rawValue, forKey: "aiMousePrimaryButtonAction")
    }

    public var aiMouseSecondaryButtonAction: AiMouseButtonAction {
        Self.defaults.string(forKey: "aiMouseSecondaryButtonAction")
            .flatMap(AiMouseButtonAction.init(rawValue:)) ?? .dictateEnglish
    }

    public func setAiMouseSecondaryButtonAction(_ action: AiMouseButtonAction) {
        Self.set(action.rawValue, forKey: "aiMouseSecondaryButtonAction")
    }

    public var aiMouseAiButtonAction: AiMouseButtonAction {
        Self.defaults.string(forKey: "aiMouseAiButtonAction")
            .flatMap(AiMouseButtonAction.init(rawValue:)) ?? .pressEnter
    }

    public func setAiMouseAiButtonAction(_ action: AiMouseButtonAction) {
        Self.set(action.rawValue, forKey: "aiMouseAiButtonAction")
    }
}
