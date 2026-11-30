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

import AppKit
import ApplicationServices
import AVFoundation
import ServiceManagement
import SwiftUI
import JotCore

/// First-launch AI Mouse onboarding: welcome → Deepgram key & language →
/// AI Mouse identification & interactive button test → microphone (Mac or Mouse) →
/// Accessibility → mouse gestures → try it → done.
@MainActor
final class OnboardingWindowController: NSWindowController, NSWindowDelegate {
    private var onClosed: (() -> Void)?

    convenience init(
        aiMouseEngine: AiMouseHIDEngine,
        onFinished: @escaping () -> Void,
        onClosed: @escaping () -> Void,
        latestRecord: @escaping () -> DictationRecord? = { nil }
    ) {
        let window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 660, height: 590),
            styleMask: [.titled, .closable, .fullSizeContentView],
            backing: .buffered,
            defer: false
        )
        window.title = ""
        window.titlebarAppearsTransparent = true
        window.contentView = NSHostingView(
            rootView: OnboardingFlow(
                aiMouseEngine: aiMouseEngine,
                onFinished: onFinished,
                latestRecord: latestRecord
            )
            .frame(width: 660, height: 590)
        )
        window.setContentSize(NSSize(width: 660, height: 590))
        window.center()
        // Keep the wizard visible above System Settings when granting Input Monitoring / Mic / Accessibility.
        window.level = .floating
        window.collectionBehavior = [.moveToActiveSpace, .fullScreenAuxiliary]
        self.init(window: window)
        self.onClosed = onClosed
        window.delegate = self
    }

    func windowWillClose(_ notification: Notification) {
        NotificationCenter.default.post(name: .onboardingWindowClosed, object: nil)
        onClosed?()
    }
}

extension Notification.Name {
    static let onboardingWindowClosed = Notification.Name("com.ammaar.jot.onboarding.closed")
    static let onboardingJumpToScreen = Notification.Name("com.ammaar.jot.onboarding.jump")
}

private struct OnboardingFlow: View {
    let aiMouseEngine: AiMouseHIDEngine
    let onFinished: () -> Void
    var latestRecord: () -> DictationRecord? = { nil }

    enum Screen: Int, CaseIterable {
        case welcome, apiKey, aiMouse, microphone, accessibility, howTo, tryIt, done
    }

    @State private var screen: Screen = .welcome
    @State private var backStack: [Screen] = []

    var body: some View {
        VStack(spacing: 0) {
            Spacer(minLength: JotUI.Spacing.m)
            currentScreen
                .frame(maxWidth: 520)
                .transition(.asymmetric(
                    insertion: .move(edge: .trailing).combined(with: .opacity),
                    removal: .move(edge: .leading).combined(with: .opacity)
                ))
                .id(screen)
            Spacer()
            progressDots
                .padding(.bottom, JotUI.Spacing.l)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(JotUI.Colors.windowBackground)
        .overlay(alignment: .topLeading) {
            if !backStack.isEmpty {
                Button(action: goBack) {
                    Label("Back", systemImage: "chevron.left")
                        .font(JotUI.TypeScale.body())
                        .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                        .padding(.horizontal, JotUI.Spacing.s)
                        .padding(.vertical, 6)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .keyboardShortcut("[", modifiers: .command)
                .padding(.leading, JotUI.Spacing.s)
                .padding(.top, JotUI.Spacing.s)
                .transition(.opacity)
            }
        }
        .animation(JotMotion.expressiveDefaultSpatial, value: screen)
        .onReceive(NotificationCenter.default.publisher(for: .onboardingJumpToScreen)) { note in
            if let index = note.object as? Int, let target = Screen(rawValue: index) {
                backStack.append(screen)
                screen = target
            }
        }
    }

    @ViewBuilder
    private var currentScreen: some View {
        switch screen {
        case .welcome: WelcomeScreen(onNext: { advance() })
        case .apiKey: APIKeyScreen(onNext: { advance() })
        case .aiMouse: AiMouseSetupScreen(engine: aiMouseEngine, onNext: { advance() })
        case .microphone: MicScreen(aiMouseEngine: aiMouseEngine, onNext: { advance() })
        case .accessibility: AccessibilityScreen(onNext: { advance() })
        case .howTo: HowToScreen(engine: aiMouseEngine, onNext: { advance() })
        case .tryIt: TryItScreen(engine: aiMouseEngine, onNext: { advance() }, latestRecord: latestRecord)
        case .done: DoneScreen(engine: aiMouseEngine, onFinish: onFinished)
        }
    }

    private func advance() {
        let next = Screen(rawValue: screen.rawValue + 1) ?? .done
        backStack.append(screen)
        screen = next
    }

    private func goBack() {
        guard let previous = backStack.popLast() else { return }
        screen = previous
    }

    private var progressDots: some View {
        HStack(spacing: JotUI.Spacing.xs) {
            ForEach(Screen.allCases, id: \.rawValue) { s in
                Circle()
                    .fill(s == screen ? JotUI.Colors.primary : JotUI.Colors.outlineVariant)
                    .frame(width: 6, height: 6)
            }
        }
    }
}

// MARK: - Shared pieces

private struct ScreenScaffold<Content: View>: View {
    let headline: String
    let body_: String
    let content: Content
    @Environment(\.colorScheme) private var scheme

    init(_ headline: String, _ body: String, @ViewBuilder content: () -> Content) {
        self.headline = headline
        self.body_ = body
        self.content = content()
    }

    var body: some View {
        VStack(spacing: JotUI.Spacing.m) {
            Text(headline)
                .font(JotUI.TypeScale.display(grad: scheme == .dark ? 25 : 0))
                .foregroundStyle(JotUI.Colors.onSurface)
                .multilineTextAlignment(.center)
            Text(body_)
                .font(JotUI.TypeScale.body(grad: scheme == .dark ? 25 : 0))
                .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                .multilineTextAlignment(.center)
                .fixedSize(horizontal: false, vertical: true)
            content
        }
    }
}

private struct PrimaryButton: View {
    let title: String
    var disabled = false
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            Text(title)
                .font(JotUI.TypeScale.title())
                .foregroundStyle(disabled ? JotUI.Colors.onSurface.opacity(0.55) : JotUI.Colors.onPrimary)
                .padding(.horizontal, JotUI.Spacing.xl)
                .padding(.vertical, JotUI.Spacing.s)
                .background(Capsule().fill(disabled
                    ? JotUI.Colors.onSurface.opacity(0.14)
                    : JotUI.Colors.primary))
        }
        .buttonStyle(.plain)
        .disabled(disabled)
    }
}

private struct PermissionCard: View {
    let icon: String
    let title: String
    let granted: Bool
    var actionTitle = "Grant"
    let action: () -> Void

    var body: some View {
        HStack(spacing: JotUI.Spacing.s) {
            Image(systemName: icon)
                .font(.system(size: 18))
                .foregroundStyle(granted ? JotUI.Colors.success : JotUI.Colors.primary)
                .frame(width: 28)
            Text(title)
                .font(JotUI.TypeScale.body())
                .foregroundStyle(JotUI.Colors.onSurface)
            Spacer()
            if granted {
                Image(systemName: "checkmark.circle.fill")
                    .foregroundStyle(JotUI.Colors.success)
                    .transition(.scale.combined(with: .opacity))
            } else {
                Button(actionTitle, action: action)
                    .buttonStyle(.bordered)
            }
        }
        .padding(JotUI.Spacing.m)
        .background(RoundedRectangle(cornerRadius: JotUI.Radius.large).fill(JotUI.Colors.surface))
        .overlay(RoundedRectangle(cornerRadius: JotUI.Radius.large).strokeBorder(JotUI.Colors.outlineVariant.opacity(0.3), lineWidth: 1))
        .animation(JotMotion.expressiveFastSpatial, value: granted)
    }
}

// MARK: - 1. Welcome

private struct WelcomeScreen: View {
    let onNext: () -> Void
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var demoLevel: Float = 0
    @State private var heardShown = ""
    @State private var cleanShown = ""
    @State private var demoTask: Task<Void, Never>?

    private static let heardLine = "эээ давай созвонимся в час… нет, лучше в два часа"
    private static let cleanLine = "Давай созвонимся в два часа."

    var body: some View {
        ScreenScaffold(
            "Speak with your AI Mouse.",
            "Click or hold your AI Mouse voice button, speak in Russian or 40+ languages, and clean text lands right at your cursor."
        ) {
            VStack(spacing: JotUI.Spacing.m) {
                WaveformView(level: demoLevel, processing: false)
                    .frame(width: 200, height: 48)
                    .background(Capsule().fill(JotUI.Colors.surface).shadow(color: .black.opacity(0.15), radius: 10, y: 2))
                demoText
                    .frame(width: 440, height: 48)
                PrimaryButton(title: "Set up AI Mouse", action: onNext)
            }
        }
        .onAppear(perform: startDemo)
        .onDisappear {
            demoTask?.cancel()
            demoTask = nil
        }
    }

    @ViewBuilder
    private var demoText: some View {
        if reduceMotion {
            VStack(spacing: 2) {
                Text("“\(Self.heardLine)”")
                    .font(JotUI.TypeScale.labelSmall())
                    .italic()
                    .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                Text(Self.cleanLine)
                    .font(JotUI.TypeScale.body())
                    .foregroundStyle(JotUI.Colors.onSurface)
            }
        } else {
            VStack(spacing: 2) {
                Text(heardShown.isEmpty ? " " : "“\(heardShown)”")
                    .font(JotUI.TypeScale.labelSmall())
                    .italic()
                    .foregroundStyle(JotUI.Colors.onSurfaceVariant.opacity(cleanShown.isEmpty ? 1 : 0.45))
                Text(cleanShown.isEmpty ? " " : cleanShown)
                    .font(JotUI.TypeScale.body())
                    .foregroundStyle(JotUI.Colors.onSurface)
            }
            .transaction { $0.animation = nil }
        }
    }

    private func startDemo() {
        guard !reduceMotion, demoTask == nil else { return }
        demoTask = Task { @MainActor in
            while !Task.isCancelled {
                heardShown = ""; cleanShown = ""
                for char in Self.heardLine {
                    guard !Task.isCancelled else { return }
                    heardShown.append(char)
                    demoLevel = Float.random(in: 0.35...0.8)
                    try? await Task.sleep(nanoseconds: 38_000_000)
                }
                demoLevel = 0.08
                try? await Task.sleep(nanoseconds: 450_000_000)
                for char in Self.cleanLine {
                    guard !Task.isCancelled else { return }
                    cleanShown.append(char)
                    try? await Task.sleep(nanoseconds: 30_000_000)
                }
                try? await Task.sleep(nanoseconds: 2_400_000_000)
            }
        }
    }
}

// MARK: - 2. Deepgram / Gemini Key & Language

private struct APIKeyScreen: View {
    let onNext: () -> Void
    private let settings = SettingsStore()
    @State private var provider = SettingsStore().transcriptionProvider
    @State private var deepgramLanguage = SettingsStore().deepgramLanguage
    @State private var key = ""
    @State private var validating = false
    @State private var failed = false
    @State private var saveFailed = false
    @State private var noModelAccess = false
    @State private var rejection: String?
    @State private var unverified = false
    @State private var replacing = false
    @State private var storedKeyExists = KeychainStore.hasActiveProviderKey()
    private var showingField: Bool { !storedKeyExists || replacing }

    private var providerTitle: String {
        provider == .deepgram ? "Deepgram" : "Gemini"
    }

    var body: some View {
        ScreenScaffold(
            "Bring your own key.",
            provider == .deepgram
                ? "Jot AI Mouse uses Deepgram Nova-3 for fast Russian & 40+ language dictation. Your key stays in macOS Keychain."
                : "Jot uses your Gemini API key. It's stored in your Mac's Keychain and only ever sent to Google."
        ) {
            VStack(spacing: JotUI.Spacing.s) {
                Picker("Engine", selection: $provider) {
                    ForEach(SettingsStore.TranscriptionProvider.allCases) { p in
                        Text(p.displayName).tag(p)
                    }
                }
                .labelsHidden()
                .pickerStyle(.segmented)
                .frame(width: 360)
                .onChange(of: provider) { _, newProvider in
                    settings.setTranscriptionProvider(newProvider)
                    storedKeyExists = KeychainStore.hasActiveProviderKey()
                    replacing = false
                    key = ""
                    failed = false
                    rejection = nil
                    unverified = false
                    noModelAccess = false
                }

                if provider == .deepgram {
                    HStack(spacing: 8) {
                        Text("Language:")
                            .font(JotUI.TypeScale.labelSmall())
                            .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                        Picker("Language", selection: $deepgramLanguage) {
                            ForEach(SettingsStore.DeepgramLanguagePreset.all) { lang in
                                Text(lang.label).tag(lang.code)
                            }
                        }
                        .labelsHidden()
                        .pickerStyle(.menu)
                        .frame(maxWidth: 270)
                        .onChange(of: deepgramLanguage) { _, code in
                            settings.setDeepgramLanguage(code)
                        }
                    }
                }

                if !showingField {
                    Label("\(providerTitle) key already in your Keychain", systemImage: "checkmark.circle.fill")
                        .font(JotUI.TypeScale.body())
                        .foregroundStyle(JotUI.Colors.success)
                        .padding(.top, 4)
                    Button("Use a different key") {
                        replacing = true
                        key = ""
                        rejection = nil
                        unverified = false
                        noModelAccess = false
                    }
                    .buttonStyle(.plain)
                    .font(JotUI.TypeScale.labelSmall())
                    .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                } else {
                    SecureField("Paste your \(providerTitle) API key", text: $key)
                        .textFieldStyle(.roundedBorder)
                        .font(JotUI.TypeScale.code)
                        .frame(width: 340)
                    if failed {
                        Text(rejection.map { "That key was rejected: \($0)" }
                             ?? "That key didn't work — check it in \(provider == .deepgram ? "Deepgram Console" : "Google AI Studio").")
                            .font(JotUI.TypeScale.labelSmall())
                            .foregroundStyle(JotUI.Colors.error)
                            .multilineTextAlignment(.center)
                            .fixedSize(horizontal: false, vertical: true)
                            .frame(maxWidth: 340)
                    }
                    if unverified {
                        Text("Couldn't reach \(providerTitle) to check this key — saved it anyway.")
                            .font(JotUI.TypeScale.labelSmall())
                            .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                            .multilineTextAlignment(.center)
                            .fixedSize(horizontal: false, vertical: true)
                            .frame(maxWidth: 340)
                    }
                    if saveFailed {
                        Text("Couldn't save to your Mac's Keychain — try again.")
                            .font(JotUI.TypeScale.labelSmall())
                            .foregroundStyle(JotUI.Colors.error)
                    }
                    if noModelAccess {
                        Text("That key works, but it can't reach Gemini's transcription model yet. Setup continues.")
                            .font(JotUI.TypeScale.labelSmall())
                            .foregroundStyle(JotUI.Colors.error)
                            .multilineTextAlignment(.center)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                    if provider == .deepgram {
                        Link("Get a free $200 credit key in Deepgram Console", destination: JotLinks.deepgramConsole)
                            .font(JotUI.TypeScale.labelSmall())
                    } else {
                        Link("Get a key in Google AI Studio", destination: URL(string: "https://aistudio.google.com/apikey")!)
                            .font(JotUI.TypeScale.labelSmall())
                    }
                }
                if validating {
                    ProgressView().controlSize(.small)
                } else {
                    PrimaryButton(title: showingField ? "Save & continue" : "Continue",
                                  disabled: showingField && key.trimmingCharacters(in: .whitespaces).isEmpty) {
                        showingField ? validate() : onNext()
                    }
                    .padding(.top, 4)
                    if showingField {
                        Button("I'll add it later", action: onNext)
                            .buttonStyle(.plain)
                            .font(JotUI.TypeScale.labelSmall())
                            .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                    }
                }
            }
        }
    }

    private func validate() {
        guard !validating else { return }
        let candidate = key.trimmingCharacters(in: .whitespacesAndNewlines)
        validating = true
        failed = false
        rejection = nil
        unverified = false
        noModelAccess = false
        Task {
            let check: GeminiClient.KeyCheck
            if provider == .deepgram {
                let client = DeepgramClient(apiKey: { candidate })
                check = await client.validateKey(endpoint: settings.deepgramConfig.endpoint)
            } else {
                let client = GeminiClient(apiKey: { candidate })
                check = await client.validateKey(endpoint: settings.geminiConfig.endpoint)
                if check == .valid {
                    let config = settings.geminiConfig
                    noModelAccess = await client.resolveAvailableModel(
                        from: [config.transcribeModel], endpoint: config.endpoint
                    ) == nil
                }
            }

            if case .rejected(let detail) = check {
                rejection = detail
                failed = true
                validating = false
                return
            }

            unverified = (check == .unreachable)

            let saved = (provider == .deepgram)
                ? KeychainStore.saveDeepgramAPIKey(candidate)
                : KeychainStore.saveAPIKey(candidate)
            guard saved else {
                saveFailed = true
                validating = false
                return
            }
            storedKeyExists = true
            replacing = false
            validating = false
            if unverified {
                try? await Task.sleep(nanoseconds: 1_600_000_000)
            }
            onNext()
        }
    }
}

// MARK: - 3. AI Mouse Identification & Live Button Checker

private struct AiMouseSetupScreen: View {
    @ObservedObject var engine: AiMouseHIDEngine
    let onNext: () -> Void
    @State private var seenGestures: Set<AiMouseProtocol.ButtonGesture> = []
    @State private var testedEvent: AiMouseHIDEngine.ButtonTestEvent?

    private var needsPermission: Bool {
        if case .permissionDenied = engine.connectionState { return true }
        return !engine.inputMonitoringGranted
    }

    private var headline: String {
        if testedEvent != nil { return "Button verified!" }
        if let info = engine.detectedMouse { return "Found \(info.name)." }
        return "Connect your AI Mouse."
    }

    private var subtitle: String {
        if testedEvent != nil {
            return "Try clicking, holding, or double-clicking any button on your mouse — Jot sees all of them."
        }
        if needsPermission {
            return "macOS needs Input Monitoring permission before Jot can read hardware buttons from your Bluetooth mouse."
        }
        if engine.detectedMouse != nil {
            return "Press your mouse Voice, Translate, or AI button right now to verify the connection."
        }
        return "Pair your AiMouse M108L / MicLink mouse in macOS Bluetooth Settings (or plug in its 2.4 GHz dongle). Quit MicLink Pro if running."
    }

    var body: some View {
        ScreenScaffold(headline, subtitle) {
            VStack(spacing: JotUI.Spacing.s) {
                hardwareCard

                if needsPermission {
                    PermissionCard(
                        icon: "hand.tap.fill",
                        title: "Input Monitoring (for mouse buttons)",
                        granted: !needsPermission,
                        actionTitle: "Grant"
                    ) {
                        _ = AiMouseHIDEngine.requestInputMonitoringPermission()
                        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ListenEvent")!)
                    }
                } else {
                    buttonTestCard
                }

                HStack(spacing: JotUI.Spacing.m) {
                    if testedEvent != nil {
                        PrimaryButton(title: "Continue", action: onNext)
                    } else if engine.isConnected {
                        PrimaryButton(title: "Continue", action: onNext)
                    } else {
                        Button("Skip for now", action: onNext)
                            .buttonStyle(.plain)
                            .font(JotUI.TypeScale.body())
                            .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                    }
                }
                .padding(.top, 4)
            }
        }
        .onAppear {
            engine.start()
            engine.refreshInputMonitoringStatus()
            engine.interceptForTesting = true
        }
        .onDisappear {
            engine.interceptForTesting = false
        }
        .onReceive(NotificationCenter.default.publisher(for: .onboardingWindowClosed)) { _ in
            engine.interceptForTesting = false
        }
        .onChange(of: engine.lastButtonEvent) { _, ev in
            guard let ev else { return }
            testedEvent = ev
            seenGestures.insert(ev.gesture)
        }
    }

    private var hardwareCard: some View {
        HStack(spacing: JotUI.Spacing.s) {
            ZStack {
                RoundedRectangle(cornerRadius: 10)
                    .fill(engine.isConnected ? JotUI.Colors.success.opacity(0.14) : JotUI.Colors.primary.opacity(0.12))
                    .frame(width: 42, height: 42)
                Image(systemName: "computermouse.fill")
                    .font(.system(size: 20))
                    .foregroundStyle(engine.isConnected ? JotUI.Colors.success : JotUI.Colors.primary)
            }
            VStack(alignment: .leading, spacing: 2) {
                HStack(spacing: 6) {
                    Text(engine.detectedMouse?.name ?? "Searching for AI Mouse…")
                        .font(JotUI.TypeScale.title())
                        .foregroundStyle(JotUI.Colors.onSurface)
                    if let pct = engine.detectedMouse?.batteryPercent {
                        Label("\(pct)%", systemImage: "battery.100")
                            .font(JotUI.TypeScale.labelSmall())
                            .foregroundStyle(JotUI.Colors.success)
                            .padding(.horizontal, 6)
                            .padding(.vertical, 2)
                            .background(Capsule().fill(JotUI.Colors.success.opacity(0.12)))
                    }
                }
                if let info = engine.detectedMouse {
                    let fw = info.firmwareVersion.map { " · FW \($0)" } ?? ""
                    Text("\(info.manufacturer) · \(info.vidPidLabel) · \(info.transport)\(fw)")
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                } else {
                    Text("Telink / MicLink / VenFish · Bluetooth HID & 2.4 GHz")
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                }
            }
            Spacer()
            if engine.isConnected {
                Image(systemName: "checkmark.circle.fill")
                    .font(.system(size: 18))
                    .foregroundStyle(JotUI.Colors.success)
            } else {
                ProgressView().controlSize(.small)
            }
        }
        .padding(JotUI.Spacing.m)
        .background(RoundedRectangle(cornerRadius: JotUI.Radius.large).fill(JotUI.Colors.surface))
        .overlay(RoundedRectangle(cornerRadius: JotUI.Radius.large).strokeBorder(JotUI.Colors.outlineVariant.opacity(0.35), lineWidth: 1))
    }

    private var buttonTestCard: some View {
        VStack(spacing: JotUI.Spacing.s) {
            if let ev = testedEvent {
                HStack(spacing: 10) {
                    Image(systemName: "checkmark.seal.fill")
                        .font(.system(size: 22))
                        .foregroundStyle(JotUI.Colors.success)
                    VStack(alignment: .leading, spacing: 2) {
                        Text(ev.button.displayName)
                            .font(JotUI.TypeScale.title())
                            .foregroundStyle(JotUI.Colors.onSurface)
                        HStack(spacing: 6) {
                            Text(ev.gesture.displayName)
                                .font(JotUI.TypeScale.labelSmall())
                                .foregroundStyle(JotUI.Colors.primary)
                                .padding(.horizontal, 7)
                                .padding(.vertical, 2)
                                .background(Capsule().fill(JotUI.Colors.primary.opacity(0.12)))
                            Text(String(format: "Code 0x%02X · %@", ev.rawCode, ev.transport))
                                .font(JotUI.TypeScale.code)
                                .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                        }
                    }
                    Spacer()
                }
            } else {
                HStack(spacing: 10) {
                    Image(systemName: "cursorarrow.click.2")
                        .font(.system(size: 20))
                        .foregroundStyle(JotUI.Colors.primary)
                    Text("Press your mouse Voice button (Click, Double-Click, or Hold)…")
                        .font(JotUI.TypeScale.body())
                        .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                    Spacer()
                }
            }

            HStack(spacing: 8) {
                gesturePill("Short Click", active: seenGestures.contains(.shortClick))
                gesturePill("Double Click", active: seenGestures.contains(.doubleClick))
                gesturePill("Hold", active: seenGestures.contains(.longPressDown) || seenGestures.contains(.longPressUp))
            }
        }
        .padding(JotUI.Spacing.m)
        .background(RoundedRectangle(cornerRadius: JotUI.Radius.large).fill(JotUI.Colors.surface))
        .overlay(
            RoundedRectangle(cornerRadius: JotUI.Radius.large)
                .strokeBorder(testedEvent != nil ? JotUI.Colors.success.opacity(0.55) : JotUI.Colors.outlineVariant.opacity(0.35), lineWidth: 1.5)
        )
        .animation(JotMotion.expressiveFastSpatial, value: testedEvent)
    }

    private func gesturePill(_ title: String, active: Bool) -> some View {
        HStack(spacing: 4) {
            Image(systemName: active ? "checkmark.circle.fill" : "circle")
                .font(.system(size: 11))
            Text(title)
                .font(JotUI.TypeScale.labelSmall())
        }
        .foregroundStyle(active ? JotUI.Colors.success : JotUI.Colors.onSurfaceVariant)
        .padding(.horizontal, 9)
        .padding(.vertical, 4)
        .background(Capsule().fill(active ? JotUI.Colors.success.opacity(0.12) : JotUI.Colors.surfaceContainer))
    }
}

// MARK: - 4. Microphone (Mac Mic OR AI Mouse Built-in Mic)

private struct MicScreen: View {
    @ObservedObject var aiMouseEngine: AiMouseHIDEngine
    let onNext: () -> Void
    private let settings = SettingsStore()

    @State private var audioSource = SettingsStore().aiMouseAudioSource
    @State private var granted = AVCaptureDevice.authorizationStatus(for: .audio) == .authorized
    @State private var level: Float = 0
    @State private var macMeter: AudioCaptureEngine?
    @State private var mouseMeter: AiMouseAudioCapture?
    @State private var heard = false
    @State private var advancing = false
    @State private var speechFrames = 0
    @State private var inputs: [AudioInputDevices.Device] = []
    @State private var selectedInput: AudioDeviceID?
    @State private var meterTicks = 0
    @State private var deadDevice = false
    @State private var deadCheck: Timer?
    @State private var maxLevel: Float = 0
    @State private var settled = false
    @State private var player: AVAudioPlayer?
    @State private var isPlayingBack = false
    @State private var denied = AVCaptureDevice.authorizationStatus(for: .audio) == .denied
        || AVCaptureDevice.authorizationStatus(for: .audio) == .restricted

    private var scratchURL: URL {
        FileManager.default.temporaryDirectory.appendingPathComponent("onboarding-mic-test.caf")
    }

    private var canListen: Bool {
        audioSource == .mouseMic ? aiMouseEngine.isConnected : granted
    }

    private var headline: String {
        if heard { return "Loud and clear!" }
        if canListen { return "Say hello." }
        if audioSource == .mouseMic { return "Mouse not connected." }
        return denied ? "The mic is switched off." : "Turn on the mic."
    }

    private var sub: String {
        if heard {
            return audioSource == .mouseMic
                ? "Jot received your voice from your AI Mouse microphone. You can play back the clip or continue."
                : "Your Mac microphone is working great."
        }
        if audioSource == .mouseMic {
            return aiMouseEngine.isConnected
                ? "Speak a few words into your AI Mouse built-in microphone — watch the level bar move."
                : "Connect your AI Mouse first, or switch to your Mac microphone below."
        }
        if granted { return "Jot is listening — speak a few words to check your mic." }
        return denied
            ? "macOS only asks once. Turn Jot AI Mouse on under Privacy & Security → Microphone, then come back."
            : "macOS asks once. Jot only ever records while you're dictating."
    }

    var body: some View {
        ScreenScaffold(headline, sub) {
            VStack(spacing: JotUI.Spacing.m) {
                Picker("Audio Source", selection: $audioSource) {
                    Text("Mac Microphone (Best quality)").tag(SettingsStore.AiMouseAudioSource.systemMic)
                    Text("AI Mouse Built-in Mic (Bluetooth)").tag(SettingsStore.AiMouseAudioSource.mouseMic)
                }
                .labelsHidden()
                .pickerStyle(.segmented)
                .frame(width: 420)
                .onChange(of: audioSource) { _, newSource in
                    settings.setAiMouseAudioSource(newSource)
                    stopPlayback()
                    heard = false
                    speechFrames = 0
                    stopMeter()
                    if (newSource == .mouseMic && aiMouseEngine.isConnected) || (newSource == .systemMic && granted) {
                        startMeter()
                    }
                }

                if canListen {
                    ZStack {
                        WaveformView(level: level, processing: false)
                            .opacity(heard ? 0 : 1)
                        if heard {
                            HStack(spacing: 8) {
                                Image(systemName: "checkmark.circle.fill")
                                    .font(.system(size: 22))
                                    .foregroundStyle(JotUI.Colors.success)
                                Text("Voice detected · \(Int(min(100, maxLevel * 100)))%")
                                    .font(JotUI.TypeScale.body())
                                    .foregroundStyle(JotUI.Colors.onSurface)
                            }
                            .transition(.scale.combined(with: .opacity))
                        }
                    }
                    .frame(width: 240, height: 48)
                    .background(Capsule().fill(JotUI.Colors.surface).shadow(color: .black.opacity(0.15), radius: 10, y: 2))
                    .animation(JotMotion.expressiveDefaultSpatial, value: heard)
                    .onAppear {
                        aiMouseEngine.interceptForTesting = true
                        startMeter()
                    }
                    .onDisappear {
                        aiMouseEngine.interceptForTesting = false
                        stopPlayback()
                        stopMeter()
                    }
                    .onReceive(NotificationCenter.default.publisher(for: .onboardingWindowClosed)) { _ in
                        aiMouseEngine.interceptForTesting = false
                        stopPlayback()
                        stopMeter()
                    }

                    // Live numeric level bar so the user immediately sees whether real voice signal is arriving.
                    if !heard {
                        VStack(spacing: 4) {
                            GeometryReader { geo in
                                ZStack(alignment: .leading) {
                                    Capsule().fill(JotUI.Colors.surfaceContainer)
                                    Capsule()
                                        .fill(level > 0.14 ? JotUI.Colors.success : JotUI.Colors.primary)
                                        .frame(width: max(6, geo.size.width * CGFloat(min(1, level))))
                                        .animation(.linear(duration: 0.06), value: level)
                                }
                            }
                            .frame(width: 260, height: 8)

                            HStack(spacing: 10) {
                                Text("Level: \(Int(min(100, level * 100)))%")
                                Text("Peak: \(Int(min(100, maxLevel * 100)))%")
                                if audioSource == .mouseMic, aiMouseEngine.audioPacketsReceived > 0 {
                                    Text("\(aiMouseEngine.lastAudioSampleRateHz / 1000) kHz · \(aiMouseEngine.audioPacketsReceived) pkts")
                                }
                            }
                            .font(JotUI.TypeScale.code)
                            .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                        }
                    }

                    if let status = micStatus {
                        Text(status.text)
                            .font(JotUI.TypeScale.labelSmall())
                            .foregroundStyle(status.bad ? JotUI.Colors.error : JotUI.Colors.onSurfaceVariant)
                            .multilineTextAlignment(.center)
                            .fixedSize(horizontal: false, vertical: true)
                            .frame(maxWidth: 400)
                            .transition(.opacity)
                    }

                    if audioSource == .systemMic && inputs.count > 1 && !heard {
                        Picker("", selection: Binding(
                            get: { selectedInput ?? AudioInputDevices.currentDefaultID() },
                            set: { newValue in
                                guard let newValue, newValue != selectedInput else { return }
                                selectedInput = newValue
                                AudioInputDevices.setDefault(id: newValue)
                                heard = false
                                speechFrames = 0
                                stopMeter()
                                startMeter()
                            }
                        )) {
                            ForEach(inputs) { device in
                                Text(device.name).tag(Optional(device.id))
                            }
                        }
                        .labelsHidden()
                        .pickerStyle(.menu)
                        .frame(maxWidth: 280)
                        .font(JotUI.TypeScale.labelSmall())
                    }

                    if heard {
                        HStack(spacing: JotUI.Spacing.s) {
                            Button(isPlayingBack ? "Playing…" : "Play back test audio") {
                                playRecordedClip()
                            }
                            .buttonStyle(.bordered)
                            .disabled(isPlayingBack)

                            Button("Test again") {
                                stopPlayback()
                                heard = false
                                speechFrames = 0
                                startMeter()
                            }
                            .buttonStyle(.bordered)
                        }
                        PrimaryButton(title: "Continue") { advance() }
                    } else {
                        Button("Continue without speaking") { advance() }
                            .buttonStyle(.plain)
                            .font(JotUI.TypeScale.labelSmall())
                            .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                    }
                } else if audioSource == .systemMic {
                    PermissionCard(
                        icon: "mic.fill",
                        title: "Microphone",
                        granted: granted,
                        actionTitle: denied ? "Open Settings" : "Grant"
                    ) {
                        if denied {
                            NSWorkspace.shared.open(URL(string:
                                "x-apple.systempreferences:com.apple.preference.security?Privacy_Microphone")!)
                        } else {
                            AVCaptureDevice.requestAccess(for: .audio) { ok in
                                Task { @MainActor in
                                    granted = ok
                                    denied = !ok
                                }
                            }
                        }
                    }
                    Button("Skip for now", action: { advance() })
                        .buttonStyle(.plain)
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                } else {
                    Button("Continue anyway", action: { advance() })
                        .buttonStyle(.plain)
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                }
            }
        }
        .onAppear {
            inputs = AudioInputDevices.list()
            selectedInput = AudioInputDevices.currentDefaultID()
        }
        .onReceive(NotificationCenter.default.publisher(for: .jotDefaultInputChanged).receive(on: RunLoop.main)) { _ in
            inputs = AudioInputDevices.list()
            selectedInput = AudioInputDevices.currentDefaultID()
        }
        .onChange(of: level) { _, value in
            guard !heard else { return }
            if value > 0.14 {
                speechFrames += 1
                if speechFrames >= 5 {
                    heard = true
                    // Stop meter cleanly so the CAF file flushes and can be played back immediately!
                    stopMeter(deleteScratch: false)
                }
            } else {
                speechFrames = max(0, speechFrames - 1)
            }
        }
    }

    private func advance(after delay: TimeInterval = 0) {
        guard !advancing else { return }
        advancing = true
        Task { @MainActor in
            if delay > 0 {
                try? await Task.sleep(nanoseconds: UInt64(delay * 1_000_000_000))
            }
            stopPlayback()
            stopMeter(deleteScratch: true)
            aiMouseEngine.interceptForTesting = false
            onNext()
        }
    }

    private func playRecordedClip() {
        stopPlayback()
        guard FileManager.default.fileExists(atPath: scratchURL.path) else { return }
        do {
            let p = try AVAudioPlayer(contentsOf: scratchURL)
            p.prepareToPlay()
            p.play()
            player = p
            isPlayingBack = true
            let dur = max(0.4, p.duration)
            Task { @MainActor in
                try? await Task.sleep(nanoseconds: UInt64((dur + 0.15) * 1_000_000_000))
                if player === p {
                    isPlayingBack = false
                }
            }
        } catch {
            Log.ui.error("mic check playback failed: \(error)")
        }
    }

    private func stopPlayback() {
        player?.stop()
        player = nil
        isPlayingBack = false
    }

    private var micStatus: (text: String, bad: Bool)? {
        guard !heard else { return nil }
        if audioSource == .mouseMic {
            let name = aiMouseEngine.detectedMouse?.name ?? "AI Mouse Mic"
            if deadDevice {
                return ("No audio frames arrived from \(name). Check Input Monitoring or switch to Mac Microphone above.", true)
            }
            if aiMouseEngine.audioPacketsReceived > 0 {
                return ("Stream active from \(name) — say a couple of words clearly near the mouse.", false)
            }
            return ("Opening built-in microphone on \(name)…", false)
        }

        let name = currentInputName ?? "this input"
        if deadDevice {
            return ("No sound is reaching Jot from \(name). Pick a different input below.", true)
        }
        if maxLevel >= 0.06 {
            return ("Picking up sound from \(name) — keep going.", false)
        }
        if settled {
            return ("Barely hearing anything from \(name). Speak up, or pick a different input below.", true)
        }
        return ("Listening on \(name)…", false)
    }

    private var currentInputName: String? {
        let id = selectedInput ?? AudioInputDevices.currentDefaultID()
        return inputs.first { $0.id == id }?.name
    }

    private func startMeter() {
        meterTicks = 0
        deadDevice = false
        maxLevel = 0
        level = 0
        settled = false
        deadCheck?.invalidate()
        deadCheck = Timer.scheduledTimer(withTimeInterval: 4.0, repeats: false) { _ in
            Task { @MainActor in
                if meterTicks == 0 { deadDevice = true }
                settled = true
            }
        }
        try? FileManager.default.removeItem(at: scratchURL)
        if audioSource == .mouseMic {
            let capture = AiMouseAudioCapture(mouseEngine: aiMouseEngine)
            capture.onLevel = { value in
                Task { @MainActor in
                    level = value
                    meterTicks += 1
                    maxLevel = max(maxLevel, value)
                }
            }
            try? capture.start(writingTo: scratchURL, pcmSink: nil)
            mouseMeter = capture
        } else {
            let engine = AudioCaptureEngine()
            engine.onLevel = { value in
                Task { @MainActor in
                    level = value
                    meterTicks += 1
                    maxLevel = max(maxLevel, value)
                }
            }
            try? engine.start(writingTo: scratchURL)
            macMeter = engine
        }
    }

    private func stopMeter(deleteScratch: Bool = true) {
        let mac = macMeter
        let mouse = mouseMeter
        macMeter = nil
        mouseMeter = nil
        deadCheck?.invalidate()
        deadCheck = nil
        let url = scratchURL
        Task.detached(priority: .utility) {
            if let mac { _ = await mac.stop() }
            if let mouse { _ = await mouse.stop() }
            if deleteScratch {
                try? FileManager.default.removeItem(at: url)
            }
        }
    }
}

// MARK: - 5. Accessibility

private struct AccessibilityScreen: View {
    let onNext: () -> Void
    @State private var granted = AXIsProcessTrusted()
    @State private var pollTimer: Timer?
    @State private var slowGrant = false

    var body: some View {
        ScreenScaffold("Let it type for you.", "macOS needs Accessibility permission before Jot can paste dictated text and press Enter (⏎) at your cursor.") {
            VStack(spacing: JotUI.Spacing.m) {
                PermissionCard(icon: "keyboard", title: "Accessibility", granted: granted) {
                    let options = [kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary
                    _ = AXIsProcessTrustedWithOptions(options)
                    NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility")!)
                }
                if slowGrant && !granted {
                    Text("Granted but not detected? A relaunch may be needed.")
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                }
                PrimaryButton(title: "Continue", disabled: !granted, action: onNext)
            }
        }
        .onAppear {
            pollTimer = Timer.scheduledTimer(withTimeInterval: 1.0, repeats: true) { _ in
                Task { @MainActor in
                    let trusted = AXIsProcessTrusted()
                    if trusted, !granted {
                        NotificationCenter.default.post(name: .gtSettingDidChange, object: "accessibility")
                        NSApp.activate(ignoringOtherApps: true)
                    }
                    granted = trusted
                }
            }
            Timer.scheduledTimer(withTimeInterval: 10, repeats: false) { _ in
                Task { @MainActor in slowGrant = true }
            }
        }
        .onDisappear {
            pollTimer?.invalidate()
        }
    }
}

// MARK: - 6. AI Mouse Gestures Overview

private struct HowToScreen: View {
    @ObservedObject var engine: AiMouseHIDEngine
    let onNext: () -> Void

    private var mouseName: String {
        engine.detectedMouse?.name ?? "AI Mouse"
    }

    var body: some View {
        ScreenScaffold("Your \(mouseName), supercharged.", "Click, hold, or double-click — every hardware button works out of the box.") {
            VStack(spacing: JotUI.Spacing.m) {
                VStack(alignment: .leading, spacing: JotUI.Spacing.s) {
                    gestureRow(
                        badge: "Voice · Click",
                        title: "Hands-free dictation",
                        detail: "Click once to start talking, click again to finish — no need to keep holding."
                    )
                    gestureRow(
                        badge: "Voice · Hold",
                        title: "Push-to-talk",
                        detail: "Hold while speaking, release and polished text lands at your cursor."
                    )
                    gestureRow(
                        badge: "Voice · 2× / AI",
                        title: "Send message (⏎)",
                        detail: "Double-click Voice or press the AI button to press Enter right after dictating."
                    )
                    gestureRow(
                        badge: "Translate / Side",
                        title: "English mode & Paste Last",
                        detail: "Dictate in English on demand or re-paste your last transcript. Customize all 5 buttons in Settings → AI Mouse."
                    )
                }
                .padding(JotUI.Spacing.m)
                .background(RoundedRectangle(cornerRadius: JotUI.Radius.large).fill(JotUI.Colors.surface)
                    .shadow(color: .black.opacity(0.1), radius: 12, y: 2))
                PrimaryButton(title: "Got it", action: onNext)
            }
        }
    }

    private func gestureRow(badge: String, title: String, detail: String) -> some View {
        HStack(alignment: .top, spacing: JotUI.Spacing.s) {
            Text(badge)
                .font(JotUI.TypeScale.code)
                .foregroundStyle(JotUI.Colors.primary)
                .fixedSize()
                .padding(.horizontal, 8)
                .padding(.vertical, 4)
                .background(
                    RoundedRectangle(cornerRadius: 6)
                        .fill(JotUI.Colors.primary.opacity(0.10))
                        .overlay(RoundedRectangle(cornerRadius: 6).strokeBorder(JotUI.Colors.primary.opacity(0.25), lineWidth: 1))
                )
                .frame(width: 136, alignment: .leading)
            VStack(alignment: .leading, spacing: 1) {
                Text(title)
                    .font(JotUI.TypeScale.body())
                    .foregroundStyle(JotUI.Colors.onSurface)
                Text(detail)
                    .font(JotUI.TypeScale.labelSmall())
                    .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
    }
}

// MARK: - 7. Try It Live with Your Mouse

private struct TryItScreen: View {
    @ObservedObject var engine: AiMouseHIDEngine
    let onNext: () -> Void
    var latestRecord: () -> DictationRecord? = { nil }
    @State private var text = ""
    @State private var celebrated = false
    @State private var revealRaw: String?
    @State private var revealClean: String?
    @State private var fetchTask: Task<Void, Never>?

    private var mouseName: String {
        engine.detectedMouse?.name ?? "AI Mouse"
    }
    private var hasWords: Bool {
        !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
    }
    private static let script = "Привет! Это тест голосовой диктовки через мою AI-мышку."

    var body: some View {
        ScreenScaffold("Try it.", "Click into the box below, click (or hold) your \(mouseName) Voice button, and speak:") {
            VStack(spacing: JotUI.Spacing.s) {
                if revealRaw == nil {
                    Text("“\(Self.script)”")
                        .font(JotUI.TypeScale.body())
                        .italic()
                        .foregroundStyle(JotUI.Colors.onSurface)
                        .padding(.horizontal, JotUI.Spacing.m)
                        .padding(.vertical, JotUI.Spacing.xs)
                        .background(Capsule().fill(JotUI.Colors.surfaceContainer))
                    Text("(in Russian, English, or any of 40+ languages)")
                        .font(JotUI.TypeScale.labelSmall())
                        .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                }
                ZStack(alignment: .topLeading) {
                    TextEditor(text: $text)
                        .font(JotUI.TypeScale.bodyLarge())
                        .scrollContentBackground(.hidden)
                        .padding(JotUI.Spacing.s)
                        .frame(width: 420, height: 96)
                        .background(RoundedRectangle(cornerRadius: JotUI.Radius.large).fill(JotUI.Colors.surface))
                        .overlay(RoundedRectangle(cornerRadius: JotUI.Radius.large).strokeBorder(JotUI.Colors.outlineVariant.opacity(0.4), lineWidth: 1))
                    if text.isEmpty {
                        Text("Your words will land here.")
                            .font(JotUI.TypeScale.bodyLarge())
                            .foregroundStyle(JotUI.Colors.onSurfaceVariant.opacity(0.6))
                            .padding(JotUI.Spacing.m)
                            .allowsHitTesting(false)
                    }
                }
                if let raw = revealRaw, let clean = revealClean {
                    VStack(alignment: .leading, spacing: 3) {
                        revealRow(label: "Heard", value: raw, emphasized: false)
                        revealRow(label: "Wrote", value: clean, emphasized: true)
                    }
                    .padding(JotUI.Spacing.s)
                    .frame(width: 420, alignment: .leading)
                    .background(RoundedRectangle(cornerRadius: JotUI.Radius.medium).fill(JotUI.Colors.surfaceContainer))
                    .transition(.move(edge: .bottom).combined(with: .opacity))
                } else if celebrated {
                    ConfettiBurst()
                        .frame(height: 36)
                    Text("You just dictated \(text.split(separator: " ").count) words with your \(mouseName)!")
                        .font(JotUI.TypeScale.body())
                        .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                }
                if hasWords {
                    PrimaryButton(title: "Continue", action: onNext)
                } else {
                    Button("Skip for now", action: onNext)
                        .buttonStyle(.plain)
                        .font(JotUI.TypeScale.body())
                        .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                        .padding(.vertical, JotUI.Spacing.s)
                }
            }
            .animation(JotMotion.expressiveDefaultSpatial, value: revealRaw)
        }
        .onAppear {
            // Make sure live dictation is NOT intercepted during Try It!
            engine.interceptForTesting = false
        }
        .onChange(of: text) { _, newValue in
            if !celebrated, newValue.split(separator: " ").count >= 2 {
                celebrated = true
            }
            if hasWords, fetchTask == nil {
                fetchReveal()
            }
        }
        .onDisappear {
            fetchTask?.cancel()
            fetchTask = nil
        }
    }

    private func revealRow(label: String, value: String, emphasized: Bool) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: JotUI.Spacing.xs) {
            Text(label)
                .font(JotUI.TypeScale.labelSmall())
                .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                .frame(width: 56, alignment: .trailing)
            Text(value)
                .font(emphasized ? JotUI.TypeScale.body() : JotUI.TypeScale.labelSmall())
                .italic(!emphasized)
                .foregroundStyle(emphasized ? JotUI.Colors.onSurface : JotUI.Colors.onSurfaceVariant)
                .lineLimit(2)
        }
    }

    private func fetchReveal() {
        fetchTask = Task { @MainActor in
            for delay in [0.4, 1.0] {
                try? await Task.sleep(nanoseconds: UInt64(delay * 1_000_000_000))
                guard !Task.isCancelled else { return }
                guard let record = latestRecord(),
                      let clean = record.cleanedTranscript, !clean.isEmpty else { continue }
                if let raw = record.rawTranscript, raw.lowercased() != clean.lowercased() {
                    revealRaw = raw
                    revealClean = clean
                    return
                }
            }
        }
    }
}

// MARK: - 8. Done

private struct DoneScreen: View {
    @ObservedObject var engine: AiMouseHIDEngine
    let onFinish: () -> Void
    @State private var launchAtLogin = true

    private var mouseName: String {
        engine.detectedMouse?.name ?? "AI Mouse"
    }

    var body: some View {
        ScreenScaffold(
            "You're all set.",
            "Jot AI Mouse lives in your menu bar now. Click or hold your \(mouseName) Voice button anywhere and start talking."
        ) {
            VStack(spacing: JotUI.Spacing.m) {
                Text("Powered by Deepgram Nova-3 with automatic punctuation, filler removal, and live streaming. Customize every mouse button in Settings → AI Mouse, or add custom jargon in Dictionary.")
                    .font(JotUI.TypeScale.body())
                    .foregroundStyle(JotUI.Colors.onSurfaceVariant)
                    .multilineTextAlignment(.center)
                    .fixedSize(horizontal: false, vertical: true)
                    .frame(maxWidth: 480)
                Toggle("Start Jot AI Mouse at login", isOn: $launchAtLogin)
                    .toggleStyle(.checkbox)
                PrimaryButton(title: "Start dictating") {
                    let enabled = SMAppService.mainApp.status == .enabled
                    do {
                        if launchAtLogin, !enabled {
                            try SMAppService.mainApp.register()
                        } else if !launchAtLogin, enabled {
                            try SMAppService.mainApp.unregister()
                        }
                    } catch {
                        Log.ui.error("onboarding launch-at-login failed: \(error)")
                    }
                    onFinish()
                }
            }
        }
    }
}

/// Four-color confetti — onboarding only (Reduce Motion gets a static card).
private struct ConfettiBurst: View {
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var animate = false

    var body: some View {
        if reduceMotion {
            HStack(spacing: 4) {
                ForEach(0..<4, id: \.self) { i in
                    Circle().fill(JotUI.Colors.brandQuad[i]).frame(width: 8, height: 8)
                }
            }
        } else {
            GeometryReader { geo in
                ZStack {
                    ForEach(0..<24, id: \.self) { i in
                        Circle()
                            .fill(JotUI.Colors.brandQuad[i % 4])
                            .frame(width: 6, height: 6)
                            .offset(
                                x: animate ? CGFloat((i * 37) % 200) - 100 : 0,
                                y: animate ? CGFloat((i * 23) % 60) - 40 : 0
                            )
                            .opacity(animate ? 0 : 1)
                    }
                }
                .frame(maxWidth: .infinity)
                .position(x: geo.size.width / 2, y: geo.size.height / 2)
            }
            .onAppear {
                withAnimation(.easeOut(duration: 1.2)) {
                    animate = true
                }
            }
        }
    }
}
