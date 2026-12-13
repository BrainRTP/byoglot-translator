import AppKit
import ByoGlotAppKit
import ServiceManagement
import SwiftUI

enum MacSettingsTab: String { case general, connections, templates, about }

struct MacSettingsView: View {
    @Bindable var model: AppModel
    let quick: QuickTranslateCoordinator
    @AppStorage("mac.settingsTab") private var tab: MacSettingsTab = .general
    var body: some View {
        NavigationSplitView {
            List(selection: $tab) {
                Label(AppStrings.text("mac.general"), image: "fa-sliders").tag(MacSettingsTab.general)
                Label(AppStrings.text("mac.connections"), image: "fa-server").tag(MacSettingsTab.connections)
                Label(AppStrings.text("settings.templates"), image: "fa-regular-pen-to-square").tag(MacSettingsTab.templates)
                Label(AppStrings.text("settings.about"), image: "fa-circle-info").tag(MacSettingsTab.about)
            }.listStyle(.sidebar)
                .navigationSplitViewColumnWidth(min: 220, ideal: 240, max: 320)
        } detail: {
            // Unlabelled tabs retain drafts and navigation without another tab bar.
            TabView(selection: $tab) {
                NavigationStack { MacGeneralSettings(model: model, quick: quick) }.tag(MacSettingsTab.general)
                NavigationStack { ScreenProviders(model: model) }.tag(MacSettingsTab.connections)
                NavigationStack { ScreenTemplateSettings(model: model) }.tag(MacSettingsTab.templates)
                NavigationStack { ScreenAbout(model: model) }.tag(MacSettingsTab.about)
            }.tabViewStyle(.automatic)
        }.navigationSplitViewStyle(.balanced).environment(\.byoSettingsControls, true)
            .buttonStyle(.glass).scrollContentBackground(.hidden)
            .containerBackground(.regularMaterial, for: .window)
    }
}

private struct MacGeneralSettings: View {
    @Bindable var model: AppModel
    let quick: QuickTranslateCoordinator
    @State private var loginStatus = SMAppService.mainApp.status
    @State private var changingLogin = false
    @State private var loginError: String?
    var body: some View {
        Form {
            Section {
                Toggle(AppStrings.text("mac.launchAtLogin"), isOn: Binding(get: { loginStatus == .enabled || loginStatus == .requiresApproval }, set: setLaunchAtLogin))
                    .disabled(changingLogin)
                if loginStatus == .requiresApproval {
                    Text(AppStrings.text("mac.loginApproval")).foregroundStyle(ByoColor.muted)
                    Button(AppStrings.text("mac.openLoginSettings")) { SMAppService.openSystemSettingsLoginItems() }
                }
                if let loginError { Text(loginError).foregroundStyle(ByoColor.error).textSelection(.enabled) }
            }
            Section {
                LabeledContent(AppStrings.text("mac.shortcut")) { ShortcutRecorder(coordinator: quick).fixedSize() }
                Text(AppStrings.text("mac.shortcutHelp")).foregroundStyle(ByoColor.muted)
                if let error = quick.shortcutError { Text(error).foregroundStyle(ByoColor.error).textSelection(.enabled) }
                Toggle(AppStrings.text("mac.doubleCopy"), isOn: Binding(get: { quick.doubleCopyEnabled }, set: quick.setDoubleCopy))
            }
            Section(AppStrings.text("mac.services")) {
                Text(AppStrings.text("mac.translateSelection"))
                Text(AppStrings.text("mac.servicesHelp")).foregroundStyle(ByoColor.muted)
                Button(AppStrings.text("mac.setServiceShortcut")) {
                    if let url = URL(string: "x-apple.systempreferences:com.apple.Keyboard-Settings.extension") { NSWorkspace.shared.open(url) }
                }
            }
            Section {
                NavigationLink(AppStrings.text("settings.models")) { ScreenModelSettings(model: model).modifier(MacSettingsNavigation()) }
                NavigationLink(AppStrings.text("settings.language")) { ScreenLanguageSettings(model: model).modifier(MacSettingsNavigation()) }
            }
        }
        .formStyle(.grouped)
        .navigationTitle(AppStrings.text("mac.general"))
        .onAppear { loginStatus = SMAppService.mainApp.status }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in loginStatus = SMAppService.mainApp.status }
    }

    private func setLaunchAtLogin(_ enabled: Bool) {
        changingLogin = true
        loginError = nil
        Task {
            do {
                if enabled { try SMAppService.mainApp.register() }
                else { try await SMAppService.mainApp.unregister() }
            } catch { loginError = error.localizedDescription }
            loginStatus = SMAppService.mainApp.status
            changingLogin = false
        }
    }
}
