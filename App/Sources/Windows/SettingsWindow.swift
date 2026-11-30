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

import AppKit
import Combine
import ServiceManagement
import SwiftUI
import JotCore

/// The one app window — System Settings idiom: icon-tile sidebar, grouped detail.
/// Your data (History, Dictionary) on top; app configuration below.
@MainActor
final class MainWindowController: NSWindowController {
    private var hosting: NSHostingView<MainView>?
    private let model: MainWindowModel
    private var titleObserver: AnyCancellable?

    init(
        store: HistoryStore?,
        aiMouseEngine: AiMouseHIDEngine,
        onRetry: @escaping (DictationRecord) -> Void,
        onDeleteAllHistory: @escaping () -> Void
    ) {
        model = MainWindowModel()
        let window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 900, height: 610),
            styleMask: [.titled, .closable, .miniaturizable, .fullSizeContentView],
            backing: .buffered,
            defer: false
        )
        window.title = model.selection.title
        window.titlebarAppearsTransparent = true
        window.center()
        super.init(window: window)
        titleObserver = model.$selection.sink { [weak window] section in
            window?.title = section.title
        }
        window.contentView = NSHostingView(rootView: MainView(
            model: model,
            store: store,
            aiMouseEngine: aiMouseEngine,
            onRetry: onRetry,
            onDeleteAllHistory: onDeleteAllHistory
        ))
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError() }

    func show(section: MainSection) {
        model.selection = section
        showWindow(nil)
        NSApp.activate(ignoringOtherApps: true)
    }
}

enum MainSection: String, CaseIterable, Identifiable {
    case history, dictionary
    case aiMouse, general, dictation, privacy, advanced
    case about
    var id: String { rawValue }

    var title: String {
        switch self {
        case .history: return "History"
        case .dictionary: return "Dictionary"
        case .aiMouse: return "AI Mouse"
        case .general: return "General"
        case .dictation: return "Dictation"
        case .privacy: return "Privacy & Storage"
        case .advanced: return "API Keys & Advanced"
        case .about: return "About"
        }
    }

    var icon: String {
        switch self {
        case .history: return "clock.arrow.circlepath"
        case .dictionary: return "character.book.closed.fill"
        case .aiMouse: return "computermouse.fill"
        case .general: return "gearshape.fill"
        case .dictation: return "waveform"
        case .privacy: return "hand.raised.fill"
        case .advanced: return "key.fill"
        case .about: return "info.circle.fill"
        }
    }

    var tileColor: Color {
        switch self {
        case .history: return JotUI.Colors.gBlue
        case .dictionary: return Color(nsColor: .systemOrange)
        case .aiMouse: return Color(nsColor: .systemPurple)
        case .general: return Color(nsColor: .systemGray)
        case .dictation: return Color(nsColor: .systemTeal)
        case .privacy: return Color(nsColor: .systemGreen)
        case .advanced: return Color(nsColor: .systemIndigo)
        case .about: return Color(nsColor: .systemPink)
        }
    }

    static let dataSections: [MainSection] = [.history, .dictionary]
    static let settingsSections: [MainSection] = [.aiMouse, .dictation, .general, .privacy, .advanced, .about]
}

@MainActor
final class MainWindowModel: ObservableObject {
    @Published var selection: MainSection = .history
}

private struct MainView: View {
    @ObservedObject var model: MainWindowModel
    let store: HistoryStore?
    let aiMouseEngine: AiMouseHIDEngine
    let onRetry: (DictationRecord) -> Void
    let onDeleteAllHistory: () -> Void

    var body: some View {
        HStack(spacing: 0) {
            sidebar
            Divider()
            detail
        }
        .frame(minWidth: 900, minHeight: 610)
    }

    private var sidebar: some View {
        VStack(alignment: .leading, spacing: 2) {
            Text("Jot AI Mouse")
                .font(JotUI.TypeScale.title())
                .padding(.horizontal, 14)
                .padding(.top, 20)
                .padding(.bottom, 12)
            ForEach(MainSection.dataSections) { section in
                SidebarRow(section: section, selected: model.selection == section) {
                    model.selection = section
                }
            }
            Text("Settings")
                .font(JotUI.TypeScale.labelSmall())
                .foregroundStyle(.secondary)
                .padding(.horizontal, 14)
                .padding(.top, 16)
                .padding(.bottom, 4)
            ForEach(MainSection.settingsSections) { section in
                SidebarRow(section: section, selected: model.selection == section) {
                    model.selection = section
                }
            }
            Spacer()
        }
        .padding(.horizontal, 8)
        .frame(width: 215)
        .background(.thickMaterial)
    }

    @ViewBuilder
    private var detail: some View {
        Group {
            switch model.selection {
            case .history:
                if let store {
                    HistoryPane(store: store, onRetry: onRetry)
                } else {
                    ContentUnavailableView("History unavailable", systemImage: "clock.badge.exclamationmark")
                }
            case .dictionary:
                DictionaryView()
            case .aiMouse:
                AiMousePane(engine: aiMouseEngine).formStyle(.grouped)
            case .general:
                GeneralPane().formStyle(.grouped)
            case .dictation:
                DictationPane().formStyle(.grouped)
            case .privacy:
                PrivacyPane(onDeleteAllHistory: onDeleteAllHistory).formStyle(.grouped)
            case .advanced:
                AdvancedPane().formStyle(.grouped)
            case .about:
                AboutPane()
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Color(nsColor: .windowBackgroundColor))
    }
}

private struct SidebarRow: View {
    let section: MainSection
    let selected: Bool
    let action: () -> Void
    @State private var hovering = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 8) {
                Image(systemName: section.icon)
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(.white)
                    .frame(width: 22, height: 22)
                    .background(RoundedRectangle(cornerRadius: 6).fill(section.tileColor))
                Text(section.title)
                    .font(JotUI.TypeScale.body())
                    .foregroundStyle(selected ? Color.white : .primary)
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 8)
            .padding(.vertical, 5)
            .background(
                RoundedRectangle(cornerRadius: JotUI.Radius.small)
                    .fill(selected ? JotUI.Colors.primary
                          : hovering ? Color.primary.opacity(JotUI.StateLayer.hover)
                          : .clear)
            )
        }
        .buttonStyle(.plain)
        .onHover { hovering = $0 }
        .accessibilityAddTraits(selected ? .isSelected : [])
    }
}

// MARK: - AI Mouse (VenFish / MicLink / AiMouse M108L)

struct AiMousePane: View {
    @ObservedObject var engine: AiMouseHIDEngine
    private let settings = SettingsStore()

    @State private var enabled = SettingsStore().aiMouseEnabled
    @State private var audioSource = SettingsStore().aiMouseAudioSource
    @State private var secondaryAction = SettingsStore().aiMouseSecondaryButtonAction
    @State private var aiButtonAction = SettingsStore().aiMouseAiButtonAction
    @State private var learning = false
    @State private var learnedNote: String?

    var body: some View {
        Form {
            Section {
                HStack(spacing: 10) {
                    statusIcon
                    VStack(alignment: .leading, spacing: 2) {
                        Text(statusHeadline)
                            .font(JotUI.TypeScale.body())
                        Text(statusSubtitle)
                            .font(JotUI.TypeScale.labelSmall())
                            .foregroundStyle(.secondary)
                    }
                    Spacer()
                    if case .permissionDenied = engine.connectionState {
                        Button("Open Input Monitoring") {
                            NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ListenEvent")!)
                        }
                        .buttonStyle(.borderedProminent)
                    }
                }
                .padding(.vertical, 2)

                Toggle("Enable AI Mouse hardware buttons", isOn: $enabled)
                    .onChange(of: enabled) { _, val in
                        settings.setAiMouseEnabled(val)
                    }
            } header: {
                Text("Bluetooth / 2.4 GHz AI Mouse")
            } footer: {
                Text("Supports VenFish, MicLink, and Telink Bluetooth AI mice (including AiMouse M108L). Quit MicLink Pro so it doesn't intercept mouse buttons or open Baidu. macOS requires Input Monitoring & Bluetooth permissions.")
            }

            Section {
                Picker("Microphone when using mouse button", selection: $audioSource) {
                    ForEach(SettingsStore.AiMouseAudioSource.allCases) { src in
                        Text(src.displayName).tag(src)
                    }
                }
                .onChange(of: audioSource) { _, src in
                    settings.setAiMouseAudioSource(src)
                }

                Picker("Secondary Voice / Translate button", selection: $secondaryAction) {
                    ForEach(SettingsStore.AiMouseButtonAction.allCases) { act in
                        Text(act.displayName).tag(act)
                    }
                }
                .onChange(of: secondaryAction) { _, act in
                    settings.setAiMouseSecondaryButtonAction(act)
                }

                Picker("AI / Extra button", selection: $aiButtonAction) {
                    ForEach(SettingsStore.AiMouseButtonAction.allCases) { act in
                        Text(act.displayName).tag(act)
                    }
                }
                .onChange(of: aiButtonAction) { _, act in
                    settings.setAiMouseAiButtonAction(act)
                }
            } header: {
                Text("Audio & Button Mapping")
            } footer: {
                Text("Hold the primary Voice button on your mouse to dictate, release to insert text at your cursor. Use \"AI Mouse Built-in Mic\" on Mac mini / desktops without a microphone.")
            }

            Section {
                HStack {
                    Button(learning ? "Press your mouse Voice button now…" : "Learn Custom Voice Button") {
                        if learning {
                            learning = false
                            engine.cancelLearningPrimaryButton()
                        } else {
                            learning = true
                            learnedNote = nil
                            engine.beginLearningPrimaryButton { code in
                                Task { @MainActor in
                                    engine.setCustomPrimaryCodes(down: code, up: nil)
                                    learning = false
                                    learnedNote = String(format: "Bound custom down code 0x%02X to primary Voice button.", code)
                                }
                            }
                        }
                    }
                    .disabled(!enabled)

                    if engine.customPrimaryDownCode != nil {
                        Button("Reset Default M108L Codes") {
                            engine.setCustomPrimaryCodes(down: nil, up: nil)
                            learnedNote = "Restored built-in AiMouse M108L / MicLink codes."
                        }
                    }
                    Spacer()
                    Button("Input Monitoring…") {
                        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ListenEvent")!)
                    }
                    .buttonStyle(.link)
                    Button("Bluetooth…") {
                        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Bluetooth")!)
                    }
                    .buttonStyle(.link)
                }
                if let learnedNote {
                    Text(learnedNote)
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(JotUI.Colors.success)
                }
            } header: {
                Text("Custom Firmware & Permissions")
            }

            Section {
                LabeledContent("Last button") {
                    Text(engine.lastButtonDescription)
                        .font(JotUI.TypeScale.code)
                        .foregroundStyle(.secondary)
                }
                if engine.recentPackets.isEmpty {
                    Text("Press a Voice or AI button on your mouse to see live HID / BLE packets here.")
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(.secondary)
                } else {
                    VStack(alignment: .leading, spacing: 4) {
                        ForEach(engine.recentPackets.prefix(8)) { pkt in
                            HStack(spacing: 8) {
                                Text(pkt.transport)
                                    .font(JotUI.TypeScale.code)
                                    .foregroundStyle(JotUI.Colors.primary)
                                    .frame(width: 72, alignment: .leading)
                                Text(pkt.decoded)
                                    .font(JotUI.TypeScale.labelSmall())
                                    .lineLimit(1)
                                Spacer()
                                Text(pkt.hex)
                                    .font(JotUI.TypeScale.code)
                                    .foregroundStyle(.secondary)
                                    .lineLimit(1)
                            }
                        }
                    }
                }
            } header: {
                Text("Live Hardware Monitor")
            }
        }
    }

    @ViewBuilder
    private var statusIcon: some View {
        switch engine.connectionState {
        case .connected:
            Image(systemName: "checkmark.circle.fill")
                .font(.system(size: 20))
                .foregroundStyle(JotUI.Colors.success)
        case .permissionDenied:
            Image(systemName: "exclamationmark.triangle.fill")
                .font(.system(size: 20))
                .foregroundStyle(JotUI.Colors.error)
        case .scanning:
            ProgressView().controlSize(.small)
        case .stopped:
            Image(systemName: "pause.circle")
                .font(.system(size: 20))
                .foregroundStyle(.secondary)
        }
    }

    private var statusHeadline: String {
        switch engine.connectionState {
        case .connected(let name, _):
            return "\(name) connected"
        case .permissionDenied:
            return "Input Monitoring permission required"
        case .scanning:
            return "Listening for AI Mouse (Bluetooth / 2.4 GHz)…"
        case .stopped:
            return "AI Mouse listener paused"
        }
    }

    private var statusSubtitle: String {
        switch engine.connectionState {
        case .connected(_, let transport):
            return "Active over \(transport) — hold your mouse Voice button to dictate"
        case .permissionDenied:
            return "Enable Jot AI Mouse in System Settings → Privacy & Security → Input Monitoring"
        case .scanning:
            return "Pair AiMouse M108L in macOS Bluetooth Settings or plug in its 2.4 GHz receiver"
        case .stopped:
            return "Turn on the toggle below to connect"
        }
    }
}

// MARK: - General

struct GeneralPane: View {
    private let settings = SettingsStore()

    @State private var hotkey = SettingsStore().hotkeyKey
    @State private var doubleTapLock = SettingsStore().doubleTapLockEnabled
    @State private var launchAtLogin = SMAppService.mainApp.status == .enabled

    var body: some View {
        Form {
            Section {
                Picker("Dictation key", selection: $hotkey) {
                    ForEach(HotkeyKey.allCases, id: \.self) { key in
                        Text(key.displayName).tag(key)
                    }
                }
                .onChange(of: hotkey) { _, newKey in
                    settings.setHotkeyKey(newKey)
                }
                Toggle("Double-tap to lock hands-free", isOn: $doubleTapLock)
                    .onChange(of: doubleTapLock) { _, enabled in
                        settings.setDoubleTapLock(enabled)
                    }
            } footer: {
                Text("Hold to talk. Tap Space while holding to go hands-free. Esc cancels.")
            }

            Section {
                Toggle("Start Jot at login", isOn: $launchAtLogin)
                    .onChange(of: launchAtLogin) { _, enabled in
                        // The failure-path revert below re-enters onChange with the
                        // inverted value — this guard stops the bounce from calling
                        // into SMAppService a second time.
                        guard enabled != (SMAppService.mainApp.status == .enabled) else { return }
                        do {
                            if enabled {
                                try SMAppService.mainApp.register()
                            } else {
                                try SMAppService.mainApp.unregister()
                            }
                        } catch {
                            Log.ui.error("launch-at-login toggle failed: \(error)")
                            launchAtLogin = SMAppService.mainApp.status == .enabled
                        }
                    }
            }
        }
        // Login-item state lives in macOS, not in our defaults, so it can change
        // with the app running — System Settings › General › Login Items turns it
        // off without telling us. A stale ON toggle is worse than cosmetic here:
        // the onChange guard above compares against the REAL status, so tapping
        // the stale toggle decides nothing changed and silently does nothing.
        // Re-reading on appear also covers reopening the window.
        .onAppear {
            launchAtLogin = SMAppService.mainApp.status == .enabled
            hotkey = settings.hotkeyKey
            doubleTapLock = settings.doubleTapLockEnabled
        }
        // The other panes guard the same way; these two can move under us from
        // the DEBUG jot://set driver.
        .onReceive(NotificationCenter.default.publisher(for: .gtSettingDidChange).receive(on: RunLoop.main)) { note in
            switch note.object as? String {
            case "hotkeyKey": hotkey = settings.hotkeyKey
            case "doubleTapLock": doubleTapLock = settings.doubleTapLockEnabled
            default: break
            }
        }
    }
}

// MARK: - Dictation

struct DictationPane: View {
    private let settings = SettingsStore()
    @State private var provider = SettingsStore().transcriptionProvider
    @State private var deepgramLanguage = SettingsStore().deepgramLanguage
    @State private var deepgramModel = SettingsStore().deepgramModel
    @State private var deepgramSmartFormat = SettingsStore().deepgramSmartFormat
    @State private var deepgramLive = SettingsStore().deepgramLiveStreaming
    @State private var sounds = SettingsStore().soundsEnabled
    @State private var smartTranscription = SettingsStore().smartTranscriptionEnabled
    @State private var cleanupPass = SettingsStore().smartCleanupPassEnabled
    @State private var showIdleDot = SettingsStore().showIdleIndicator
    @State private var noiseHandling = SettingsStore().experimentalNoiseHandling
    @State private var liveTranscription = SettingsStore().liveTranscription

    var body: some View {
        Form {
            Section {
                Picker("Speech recognition engine", selection: $provider) {
                    ForEach(SettingsStore.TranscriptionProvider.allCases) { p in
                        Text(p.displayName).tag(p)
                    }
                }
                .onChange(of: provider) { _, val in
                    settings.setTranscriptionProvider(val)
                }

                if provider == .deepgram {
                    Picker("Language", selection: $deepgramLanguage) {
                        ForEach(SettingsStore.DeepgramLanguagePreset.all) { lang in
                            Text(lang.label).tag(lang.code)
                        }
                    }
                    .onChange(of: deepgramLanguage) { _, code in
                        settings.setDeepgramLanguage(code)
                    }

                    Picker("Deepgram model", selection: $deepgramModel) {
                        Text("Nova-3 (Recommended — multilingual & Russian)").tag("nova-3")
                        Text("Nova-2 (Legacy)").tag("nova-2")
                    }
                    .onChange(of: deepgramModel) { _, model in
                        settings.setDeepgramModel(model)
                    }

                    Toggle("Smart formatting & punctuation", isOn: $deepgramSmartFormat)
                        .onChange(of: deepgramSmartFormat) { _, val in
                            settings.setDeepgramSmartFormat(val)
                        }

                    Toggle("Live WebSocket streaming (real-time preview)", isOn: $deepgramLive)
                        .onChange(of: deepgramLive) { _, val in
                            settings.setDeepgramLiveStreaming(val)
                            if val { LiveStats().clearStreak() }
                        }
                }
            } header: {
                Text("Transcription Engine & Language")
            } footer: {
                if provider == .deepgram {
                    Text("Deepgram Nova-3 with \"Auto-detect (multi)\" seamlessly understands Russian, English, code-switching, and 40+ languages. If live streaming drops, Jot automatically falls back to uploading the saved recording.")
                } else {
                    Text("Using Google Gemini speech recognition. Switch to Deepgram Nova-3 for fast multilingual / Russian live streaming.")
                }
            }

            Section {
                Toggle("Sounds", isOn: $sounds)
                    .onChange(of: sounds) { _, enabled in settings.setSoundsEnabled(enabled) }
                Toggle("Show resting indicator", isOn: $showIdleDot)
                    .onChange(of: showIdleDot) { _, show in settings.setShowIdleIndicator(show) }
            } footer: {
                Text("The resting dot grows into a Dictate button on hover; click it for hands-free. Off = the pill appears only while dictating.")
            }

            Section {
                Toggle("Smart transcription", isOn: $smartTranscription)
                    .onChange(of: smartTranscription) { _, enabled in
                        settings.setSmartTranscription(enabled)
                    }
            } footer: {
                Text("Removes filler words and applies self-corrections (\"at 2 — actually 3\") as it transcribes. Off = word for word — unless tone matching below is on, which rewrites either way.")
            }

            Section {
                Toggle("Match tone to the app you're in", isOn: $cleanupPass)
                    .onChange(of: cleanupPass) { _, enabled in
                        guard enabled != settings.smartCleanupPassEnabled else { return }
                        settings.setSmartCleanupPass(enabled)
                    }
                Toggle("Better hearing in loud rooms", isOn: $noiseHandling)
                    .onChange(of: noiseHandling) { _, enabled in
                        settings.setExperimentalNoiseHandling(enabled)
                    }
                Toggle("Live transcription", isOn: $liveTranscription)
                    .onChange(of: liveTranscription) { _, enabled in
                        settings.setLiveTranscription(enabled)
                        // Switching it on is an explicit "try again" — clear the
                        // streak that suppressed it, but keep the history so the
                        // footer still tells the truth about how it has gone.
                        if enabled { LiveStats().clearStreak() }
                    }
                    // The legacy transport is a different endpoint entirely, so
                    // live cannot run alongside it. Disabling the control says so;
                    // leaving it tappable but inert is the exact silent no-op this
                    // app keeps writing comments about.
                    .disabled(settings.usesLegacyTranscribeEndpoint)
            } header: {
                Text("Experimental")
            } footer: {
                if settings.usesLegacyTranscribeEndpoint {
                    Text("Live transcription is unavailable while the legacy transcription endpoint is on in Advanced.")
                } else {
                    VStack(alignment: .leading, spacing: 4) {
                        Text("Tone runs a second model over the transcript so email reads like email and chat like chat — it adds about half a second and sends the transcript text once more. Loud rooms judges your voice against the actual room noise instead of a fixed level. Live streams your voice as you speak instead of uploading at the end — if the connection stumbles it quietly falls back to the normal upload, so nothing is ever lost. All off by default.")
                        // Live failing is invisible by design — it just looks like
                        // a slower dictation — so without this the question "is it
                        // actually working?" has no answer.
                        if let summary = LiveStats().summary {
                            Text(summary)
                        }
                    }
                }
            }
        }
        .onReceive(NotificationCenter.default.publisher(for: .gtSettingDidChange).receive(on: RunLoop.main)) { note in
            if note.object as? String == "smartTranscription" {
                smartTranscription = settings.smartTranscriptionEnabled
            }
            if note.object as? String == "liveTranscription" {
                liveTranscription = settings.liveTranscription
            }
            // Auto-degrade flips this one off after three gate trips, so a stale
            // ON toggle would make the user's next tap a silent no-op.
            if note.object as? String == "smartCleanupPass" {
                cleanupPass = settings.smartCleanupPassEnabled
            }
            // jot://set drives this headlessly in DEBUG — the pane must not show
            // a stale toggle after the flag moved underneath it.
            if note.object as? String == "experimentalNoiseHandling" {
                noiseHandling = settings.experimentalNoiseHandling
            }
        }
    }
}

// MARK: - Privacy & Storage

struct PrivacyPane: View {
    let onDeleteAllHistory: () -> Void
    private let settings = SettingsStore()
    @State private var retentionDays = SettingsStore().audioRetentionDays
    @State private var confirmingDelete = false

    var body: some View {
        Form {
            Section {
                Picker("Keep audio recordings", selection: $retentionDays) {
                    Text("Never (disables Retry)").tag(-1)
                    Text("24 hours").tag(1)
                    Text("7 days").tag(7)
                    Text("30 days").tag(30)
                    Text("Forever").tag(0)
                }
                .onChange(of: retentionDays) { _, days in
                    settings.setAudioRetentionDays(days)
                    // Off the main thread — the purge walks every recording folder
                    // and would hitch the pane with a large history (the 6h timer
                    // path already detaches).
                    Task.detached(priority: .utility) {
                        RetentionPolicy(audioRetentionDays: days).purgeExpiredAudio()
                    }
                }
            } footer: {
                Text("Transcripts stay in History until you delete them.")
            }

            Section {
                LabeledContent("Audio") {
                    Text(settings.transcriptionProvider == .deepgram
                         ? "Sent directly to Deepgram with your own API key"
                         : "Sent directly to Google Gemini with your own API key")
                }
                LabeledContent("Chinese vendor servers") { Text("Never contacted — Baidu / MicLink cloud is completely bypassed") }
                LabeledContent("Dictionary terms") { Text("Sent as keyterms / vocabulary hints so names are spelled right") }
                LabeledContent("Everything else") { Text("Never leaves this Mac") }
            } header: {
                Text("What leaves your Mac")
            } footer: {
                Text("No middleman server, no vendor account, no analytics, no screenshots, no keystroke logging.")
            }

            Section {
                Button("Delete All History…", role: .destructive) {
                    confirmingDelete = true
                }
                .confirmationDialog(
                    "Delete all dictation history? Audio and transcripts will be removed from this Mac.",
                    isPresented: $confirmingDelete
                ) {
                    Button("Delete Everything", role: .destructive) { onDeleteAllHistory() }
                }
            }
        }
    }
}

// MARK: - Advanced

struct AdvancedPane: View {
    private let settings = SettingsStore()
    private static let defaultConfig = GeminiConfig()

    // Deepgram key state
    @State private var dgApiKey = ""
    @State private var dgKeyStatus: KeyStatus = KeychainStore.loadDeepgramAPIKey() == nil ? .missing : .stored
    @State private var dgEndpoint = SettingsStore().deepgramEndpointOverride ?? ""

    // Gemini key state
    @State private var apiKey = ""
    @State private var keyStatus: KeyStatus = KeychainStore.loadAPIKey() == nil ? .missing : .stored
    @State private var endpoint = SettingsStore().endpointOverride ?? ""
    @State private var transcribeModel = SettingsStore().transcribeModelOverride ?? ""
    @State private var cleanupModel = SettingsStore().cleanupModelOverride ?? ""

    enum KeyStatus { case missing, stored, validating, valid, invalid, saveFailed, savedOffline }

    private var hasStoredDgKey: Bool { dgKeyStatus == .stored || dgKeyStatus == .valid || dgKeyStatus == .savedOffline }
    private var hasStoredKey: Bool { keyStatus == .stored || keyStatus == .valid || keyStatus == .savedOffline }

    private var endpointLooksBroken: Bool {
        let trimmed = endpoint.trimmingCharacters(in: .whitespacesAndNewlines)
        return !trimmed.isEmpty && SettingsStore.usableEndpointURL(trimmed) == nil
    }
    @State private var legacyEndpoint = SettingsStore().usesLegacyTranscribeEndpoint

    var body: some View {
        Form {
            Section {
                HStack {
                    SecureField("Deepgram API key", text: $dgApiKey,
                                prompt: Text(hasStoredDgKey ? "••••••••  (stored in Keychain)" : "Paste your Deepgram API key"))
                        .font(JotUI.TypeScale.code)
                    badge(for: dgKeyStatus)
                }
                if dgKeyStatus == .invalid {
                    Text("Deepgram rejected that key — double-check it in the Deepgram Console.")
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(JotUI.Colors.error)
                }
                if dgKeyStatus == .saveFailed {
                    Text("Validated, but couldn't save to Keychain — try again.")
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(JotUI.Colors.error)
                }
                if dgKeyStatus == .savedOffline {
                    Text("You look offline — Deepgram key saved and will be used on your next dictation.")
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(.secondary)
                }
                HStack {
                    Button("Save & Validate") { saveAndValidateDeepgram() }
                        .disabled(dgApiKey.trimmingCharacters(in: .whitespaces).isEmpty)
                    if hasStoredDgKey {
                        Button("Remove Key…", role: .destructive) { removeDeepgramKey() }
                    }
                    Spacer()
                    Link("Get a free $200 credit key at Deepgram Console", destination: JotLinks.deepgramConsole)
                        .font(JotUI.TypeScale.labelSmall())
                }
                TextField("Custom Deepgram endpoint (optional)", text: $dgEndpoint,
                          prompt: Text("https://api.deepgram.com"))
                    .font(JotUI.TypeScale.code)
                    .onChange(of: dgEndpoint) { _, value in
                        let trimmed = value.trimmingCharacters(in: .whitespacesAndNewlines)
                        settings.setDeepgramEndpointOverride(trimmed.isEmpty ? nil : trimmed)
                    }
            } header: {
                Text("Deepgram API key (Default for Nova-3 / Russian / 40+ langs)")
            } footer: {
                Text("Stored securely in your Mac's Keychain and sent only to Deepgram.")
            }

            Section {
                HStack {
                    SecureField("Gemini API key", text: $apiKey,
                                prompt: Text(hasStoredKey ? "••••••••  (stored in Keychain)" : "Paste your Gemini key (optional)"))
                        .font(JotUI.TypeScale.code)
                    badge(for: keyStatus)
                }
                if keyStatus == .invalid, KeychainStore.loadAPIKey() != nil {
                    Text("That key didn't work — your saved key is unchanged.")
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(JotUI.Colors.error)
                }
                if keyStatus == .saveFailed {
                    Text("The key validated but couldn't be saved to your Keychain — try again.")
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(JotUI.Colors.error)
                }
                if keyStatus == .savedOffline {
                    Text("You look offline — key saved; it'll be checked on your first dictation.")
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(.secondary)
                }
                HStack {
                    Button("Save & Validate") { saveAndValidate() }
                        .disabled(apiKey.trimmingCharacters(in: .whitespaces).isEmpty)
                    if hasStoredKey {
                        Button("Remove Key…", role: .destructive) { removeKey() }
                    }
                    Spacer()
                    Link("Get a key in Google AI Studio", destination: URL(string: "https://aistudio.google.com/apikey")!)
                        .font(JotUI.TypeScale.labelSmall())
                }
            } header: {
                Text("Gemini API key (Optional alternative engine)")
            } footer: {
                Text("Stored in your Mac's Keychain and only ever sent to Google when Gemini is selected in Dictation.")
            }

            Section {
                TextField("Endpoint", text: $endpoint,
                          prompt: Text(Self.defaultConfig.endpoint.absoluteString))
                    .font(JotUI.TypeScale.code)
                    .onChange(of: endpoint) { _, value in
                        let trimmed = value.trimmingCharacters(in: .whitespacesAndNewlines)
                        settings.setEndpointOverride(trimmed.isEmpty ? nil : trimmed)
                    }
                if endpointLooksBroken {
                    Text("Not a valid http(s) URL — the default endpoint is being used.")
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(JotUI.Colors.error)
                }
                TextField("Transcription model", text: $transcribeModel,
                          prompt: Text(Self.defaultConfig.transcribeModel))
                    .font(JotUI.TypeScale.code)
                    .onChange(of: transcribeModel) { _, value in
                        let trimmed = value.trimmingCharacters(in: .whitespacesAndNewlines)
                        settings.setTranscribeModelOverride(trimmed.isEmpty ? nil : trimmed)
                    }
                TextField("Formatting model", text: $cleanupModel,
                          prompt: Text(Self.defaultConfig.cleanupModel))
                    .font(JotUI.TypeScale.code)
                    .onChange(of: cleanupModel) { _, value in
                        let trimmed = value.trimmingCharacters(in: .whitespacesAndNewlines)
                        settings.setCleanupModelOverride(trimmed.isEmpty ? nil : trimmed)
                    }
            } header: {
                Text("Gemini model overrides")
            } footer: {
                Text("Leave blank for defaults — every edit saves as you type.")
            }

            Section {
                Toggle("Use the previous Gemini transcription endpoint", isOn: $legacyEndpoint)
                    .onChange(of: legacyEndpoint) { _, enabled in
                        settings.setLegacyTranscribeEndpoint(enabled)
                    }
            } footer: {
                Text("Only applies when Google Gemini is selected as the speech engine.")
            }
        }
        .onReceive(NotificationCenter.default.publisher(for: .gtSettingDidChange).receive(on: RunLoop.main)) { note in
            if note.object as? String == "apiKey", keyStatus == .missing || keyStatus == .stored {
                keyStatus = KeychainStore.loadAPIKey() == nil ? .missing : .stored
            }
            if note.object as? String == "deepgramApiKey", dgKeyStatus == .missing || dgKeyStatus == .stored {
                dgKeyStatus = KeychainStore.loadDeepgramAPIKey() == nil ? .missing : .stored
            }
        }
    }

    @ViewBuilder
    private func badge(for status: KeyStatus) -> some View {
        switch status {
        case .missing:
            Image(systemName: "key.slash").foregroundStyle(.secondary)
        case .stored, .savedOffline:
            Image(systemName: "checkmark.circle").foregroundStyle(.secondary)
        case .validating:
            ProgressView().controlSize(.small)
        case .valid:
            Image(systemName: "checkmark.circle.fill").foregroundStyle(JotUI.Colors.success)
        case .invalid, .saveFailed:
            Image(systemName: "xmark.circle.fill").foregroundStyle(JotUI.Colors.error)
        }
    }

    private func saveAndValidateDeepgram() {
        let key = dgApiKey.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !key.isEmpty else { return }
        dgKeyStatus = .validating
        Task {
            let client = DeepgramClient(apiKey: { key })
            let check = await client.validateKey(endpoint: settings.deepgramConfig.endpoint)
            switch check {
            case .valid, .unreachable:
                if KeychainStore.saveDeepgramAPIKey(key) {
                    dgApiKey = ""
                    dgKeyStatus = check == .valid ? .valid : .savedOffline
                } else {
                    dgKeyStatus = .saveFailed
                }
            case .rejected:
                dgKeyStatus = .invalid
            }
        }
    }

    private func removeDeepgramKey() {
        KeychainStore.deleteDeepgramAPIKey(notify: true)
        dgApiKey = ""
        dgKeyStatus = .missing
    }

    private func saveAndValidate() {
        let key = apiKey.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !key.isEmpty else { return }
        keyStatus = .validating
        Task {
            let client = GeminiClient(apiKey: { key })
            let check = await client.validateKey(endpoint: settings.geminiConfig.endpoint)
            switch check {
            case .valid, .unreachable:
                if KeychainStore.saveAPIKey(key) {
                    apiKey = ""
                    keyStatus = check == .valid ? .valid : .savedOffline
                } else {
                    keyStatus = .saveFailed
                }
            case .rejected:
                keyStatus = .invalid
            }
        }
    }

    private func removeKey() {
        KeychainStore.deleteAPIKey(notify: true)
        apiKey = ""
        keyStatus = .missing
    }
}

// MARK: - About

struct AboutPane: View {
    static let appIcon: NSImage? = Bundle.main
        .url(forResource: "Jot", withExtension: "icns")
        .flatMap(NSImage.init(contentsOf:))

    private var version: String {
        let short = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "?"
        return "Version \(short) (\(Bundle.main.buildNumber))"
    }

    var body: some View {
        VStack(spacing: JotUI.Spacing.m) {
            Spacer()
            if let icon = AboutPane.appIcon {
                Image(nsImage: icon)
                    .resizable()
                    .frame(width: 96, height: 96)
                    .accessibilityHidden(true)
            }
            VStack(spacing: 4) {
                Text("Jot AI Mouse")
                    .font(JotUI.TypeScale.display())
                    .foregroundStyle(JotUI.Colors.onSurface)
                Text("Deepgram Nova-3 & Bluetooth AI Mouse Edition")
                    .font(JotUI.TypeScale.body())
                    .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                Text(version)
                    .font(JotUI.TypeScale.labelSmall())
                    .foregroundStyle(JotUI.Colors.onSurfaceVariant)
            }
            HStack(spacing: 4) {
                Text("Fork of")
                    .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                Link("Jot", destination: JotLinks.upstream)
                Text("by")
                    .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                Link("Ammaar Reshi", destination: JotLinks.author)
            }
            .font(JotUI.TypeScale.body())

            HStack(spacing: JotUI.Spacing.m) {
                Link("Fork Repository", destination: JotLinks.repository)
                Link("Privacy", destination: JotLinks.privacy)
                Link("Report a bug", destination: JotLinks.issues)
            }
            .font(JotUI.TypeScale.body())

            Text("Built for VenFish / MicLink / AiMouse M108L owners speaking Russian & 40+ languages.\nOpen source under the Apache License 2.0.")
                .font(JotUI.TypeScale.labelSmall())
                .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                .multilineTextAlignment(.center)
                .padding(.top, JotUI.Spacing.xs)
            Spacer()
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}
