import ByoGlotCore
import SwiftUI

public enum SettingsDestination: String, Hashable, Codable {
    case providers, language, prompt, models, templates, animation, cache, about
}

public struct ScreenSettings: View {
    @Bindable var model: AppModel
    public init(model: AppModel) { self.model = model }
    public var body: some View {
        SettingsPage(title: "settings.title") {
            ByoGroup {
                destination(.providers, title: "providers.title", subtitle: model.settings.connections.map(\.name).joined(separator: ", "))
                destination(.language, title: "settings.language", subtitle: AppStrings.language(model.targetLang))
                destination(.prompt, title: "settings.prompt", subtitle: AppStrings.profile(model.settings.globals.languageProfile))
                destination(.models, title: "settings.models", subtitle: SettingsLogic.defaultModel(settings: model.settings, main: true)?.id)
                destination(.templates, title: "settings.templates", subtitle: templateLabel(model.template))
                destination(.animation, title: "anim.title", subtitle: AppStrings.text("anim." + model.settings.resultAnimation.rawValue))
                destination(.cache, title: "cache.title")
                destination(.about, title: "settings.about")
            }
        }
        #if os(iOS)
        .navigationBarTitleDisplayMode(.large)
        #endif
        .navigationDestination(for: SettingsDestination.self) { destination in
            switch destination {
            case .providers: ScreenProviders(model: model)
            case .language: ScreenLanguageSettings(model: model)
            case .prompt: ScreenLanguagePrompt(model: model)
            case .models: ScreenModelSettings(model: model)
            case .templates: ScreenTemplateSettings(model: model)
            case .animation: ScreenAnimationSettings(model: model)
            case .cache: ScreenCacheSettings(model: model)
            case .about: ScreenAbout(model: model)
            }
        }
    }
    private func destination(_ value: SettingsDestination, title: String, subtitle: String? = nil) -> some View {
        NavigationLink(value: value) { SettingsLinkLabel(title: title, subtitle: subtitle) }.buttonStyle(.plain)
    }
}

public struct ScreenCacheSettings: View {
    @Bindable var model: AppModel
    @Environment(\.dynamicTypeSize) private var typeSize
    public init(model: AppModel) { self.model = model }
    public var body: some View {
        SettingsPage(title: "cache.title") {
            ByoGroup {
                statistic("cache.entries", value: model.cacheStatistics.count.formatted(.number.locale(AppStrings.locale)))
                statistic("cache.size", value: ByteCountFormatStyle(style: .file).locale(AppStrings.locale).format(Int64(model.cacheStatistics.byteSize)))
            }
            Note(text: AppStrings.text("cache.help"))
            ByoButton("cache.clear", kind: .danger) { Task { await model.clearTranslationCache() } }
        }.task { await model.refreshCacheStatistics() }
    }
    private func statistic(_ title: String, value: String) -> some View {
        Group {
            if typeSize.isAccessibilitySize {
                VStack(alignment: .leading, spacing: 4) { Text(AppStrings.text(title)); Text(value).monospacedDigit() }
            } else {
                HStack { Text(AppStrings.text(title)); Spacer(); Text(value).monospacedDigit() }
            }
        }.modifier(ByoTypography()).frame(maxWidth: .infinity, minHeight: 48, alignment: .leading)
            .padding(.horizontal, 16).padding(.vertical, 8)
            .overlay(alignment: .bottom) { ByoColor.border.frame(height: 0.5) }
            .accessibilityElement(children: .combine)
    }
}

private struct SettingsLinkLabel: View {
    let title: String
    var subtitle: String?
    var body: some View {
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 4) {
                Text(AppStrings.text(title)).modifier(ByoTypography())
                if let subtitle, !subtitle.isEmpty { Text(subtitle).modifier(ByoTypography(13)).foregroundStyle(ByoColor.muted) }
            }.frame(maxWidth: .infinity, alignment: .leading)
            Image(systemName: "chevron.right").foregroundStyle(ByoColor.muted).accessibilityHidden(true)
        }.frame(minHeight: 48).padding(.horizontal, 16).padding(.vertical, 8).overlay(alignment: .bottom) { ByoColor.border.frame(height: 0.5) }.contentShape(Rectangle()).modifier(ByoFocusRing())
    }
}

public struct ScreenLanguageSettings: View {
    @Bindable var model: AppModel
    @SceneStorage("settings.language.sheet") private var sheet = ""
    public init(model: AppModel) { self.model = model }
    public var body: some View {
        #if os(macOS)
        SettingsPage(title: "settings.language") {
            Section {
                MacLanguagePicker(label: "lang.dstTitle", selection: Binding(get: { model.targetLang }, set: { code in Task { await model.chooseTarget(code) } }))
                Picker(AppStrings.text("settings.uiLang"), selection: Binding(get: { model.interfaceLanguage }, set: model.setInterfaceLanguage)) {
                    ForEach(["system", "en", "ru"], id: \.self) { Text($0 == "system" ? AppStrings.text("settings.system") : AppStrings.language($0)).tag($0) }
                }
                Picker(AppStrings.text("settings.theme"), selection: Binding(get: { model.settings.theme.rawValue }, set: { value in Task { await model.updateSettings { $0.theme = ThemeChoice(rawValue: value) ?? .system } } })) {
                    ForEach(["system", "light", "dark"], id: \.self) { Text(AppStrings.text("theme." + $0)).tag($0) }
                }
            }
            Section(AppStrings.text("settings.input")) {
                SwitchRow(title: "settings.liveTranslate", value: Binding(get: { model.settings.autoTranslate }, set: { value in Task { await model.updateSettings { $0.autoTranslate = value } } }), help: "settings.liveHelp")
            }
        }
        #else
        SettingsPage(title: "settings.language") {
            ByoGroup {
                ListRow(AppStrings.text("lang.dstTitle"), value: AppStrings.language(model.targetLang)) { sheet = "target" }
                ListRow(AppStrings.text("settings.uiLang"), value: model.interfaceLanguage == "system" ? AppStrings.text("settings.system") : AppStrings.language(model.interfaceLanguage)) { sheet = "interface" }
            }
            SectionLabel("settings.theme")
            Segment(["system", "light", "dark"], selection: Binding(get: { model.settings.theme.rawValue }, set: { value in Task { await model.updateSettings { $0.theme = ThemeChoice(rawValue: value) ?? .system } } }), labels: { AppStrings.text("theme." + $0) })
            SectionLabel("settings.input")
            SwitchRow(title: "settings.liveTranslate", value: Binding(get: { model.settings.autoTranslate }, set: { value in Task { await model.updateSettings { $0.autoTranslate = value } } }), help: "settings.liveHelp")
        }.sheet(isPresented: Binding(get: { !sheet.isEmpty }, set: { if !$0 { sheet = "" } })) {
            if sheet == "target" {
                ScreenLanguageSheet(selected: model.targetLang, recent: model.recentLanguages, choose: { code in sheet = ""; Task { await model.chooseTarget(code) } }, close: { sheet = "" })
            } else {
                ByoBottomSheet("settings.uiLang", close: { sheet = "" }) {
                    ByoGroup { ForEach(["system", "en", "ru"], id: \.self) { code in
                        ListRow(code == "system" ? AppStrings.text("settings.system") : AppStrings.language(code), selected: code == model.interfaceLanguage, disclosure: false) { model.setInterfaceLanguage(code); sheet = "" }
                    } }
                }
            }
        }
        #endif
    }
}

public struct ScreenModelSettings: View {
    @Bindable var model: AppModel
    @SceneStorage("settings.models.sheet") private var sheet = ""
    @Environment(\.dynamicTypeSize) private var typeSize
    public init(model: AppModel) { self.model = model }
    public var body: some View {
        #if os(macOS)
        SettingsPage(title: "settings.models") {
            configuredPair("models.main", ref: SettingsLogic.defaultModel(settings: model.settings, main: true), slot: "main")
            configuredPair("models.external", ref: SettingsLogic.defaultModel(settings: model.settings, main: false), slot: "external")
            configuredPair("models.fallback", ref: model.settings.fallbackModel, slot: "fallback")
            Section {
                if model.settings.fallbackModel != nil { ByoButton("models.clearFallback", kind: .text) { Task { await model.updateSettings { $0.fallbackModel = nil } } } }
                Text(AppStrings.text("models.fallbackHelp")).foregroundStyle(ByoColor.muted)
            }
        }
        #else
        SettingsPage(title: "settings.models") {
            mainPair
            PickerField(label: "models.fallback", value: model.settings.fallbackModel?.id ?? AppStrings.text("main.chooseModel"), mono: model.settings.fallbackModel != nil) { sheet = "fallback" }
            if model.settings.fallbackModel != nil { ByoButton("models.clearFallback", kind: .text) { Task { await model.updateSettings { $0.fallbackModel = nil } } } }
            Note(text: AppStrings.text("models.fallbackHelp"))
        }.task { for connection in model.settings.connections { await model.warmModels(connectionId: connection.id) } }
            .sheet(isPresented: Binding(get: { ["main", "fallback"].contains(sheet) }, set: { if !$0 { sheet = "" } })) {
                ScreenModelSheet(model: model, selected: selected, choose: { ref in Task { await model.setConfiguredModel(ref, slot: sheet) } }, close: { sheet = "" })
            }
        #endif
    }
    #if os(macOS)
    private func configuredPair(_ title: String, ref: ModelRef?, slot: String) -> some View {
        let ref = model.clampedModel(ref)
        return Section(AppStrings.text(title)) {
            MacModelPicker(model: model, selected: ref) { value in
                if let value = model.clampedModel(value) { Task { await model.setConfiguredModel(value, slot: slot) } }
            }
            EffortSegment(model: model, ref: ref) { value in Task { await model.setConfiguredModel(value, slot: slot) } }
        }
    }
    #endif
    private var selected: ModelRef? {
        sheet == "fallback" ? model.settings.fallbackModel : SettingsLogic.defaultModel(settings: model.settings, main: true)
    }
    private var mainPair: some View {
        let ref = model.clampedModel(SettingsLogic.defaultModel(settings: model.settings, main: true))
        return VStack(alignment: .leading, spacing: 12) {
            SectionLabel("models.main")
            if typeSize.isAccessibilitySize { VStack(spacing: 12) { pairFields(ref) } }
            else { HStack(alignment: .top, spacing: 8) { pairFields(ref) } }
            if (ref?.variant ?? "none") != "none" { Note(text: AppStrings.text("model.thinkingNote")) }
        }
    }
    @ViewBuilder private func pairFields(_ ref: ModelRef?) -> some View {
        PickerField(label: "model.title", value: ref?.id ?? AppStrings.text("main.chooseModel"), mono: ref != nil) { sheet = "main" }
        PickerField(label: "model.effort", value: AppStrings.effort(ref?.variant), mono: true) { sheet = "main" }
            .frame(maxWidth: typeSize.isAccessibilitySize ? .infinity : 110)
    }

}

public struct ScreenLanguagePrompt: View {
    @Bindable var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State private var draftID = ""
    @State private var draft = ""
    @SceneStorage("prompt.profileSheet") private var profiles = false
    @State private var resetting = false
    @State private var discarding = false
    @State private var pendingProfile: String?
    public init(model: AppModel) { self.model = model }
    private var id: String {
        let profile = model.settings.globals.languageProfile
        if Contracts.builtinProfiles[profile] != nil { return profile }
        return Contracts.builtinProfiles[model.targetLang] != nil ? model.targetLang : Contracts.genericProfileId
    }
    private var base: String { Contracts.builtinProfiles[id] ?? "" }
    private var saved: String { model.settings.profileOverrides[id]?.text ?? base }
    private var dirty: Bool { draft != saved }
    public var body: some View {
        SettingsPage(title: "settings.prompt") {
            SwitchRow(title: "prompt.enabled", value: Binding(get: { model.settings.globals.languagePromptEnabled }, set: { enabled in Task { await model.updateSettings { $0.globals.languagePromptEnabled = enabled } } }))
            #if os(macOS)
            Picker(AppStrings.text("prompt.profile"), selection: Binding(get: { model.settings.globals.languageProfile }, set: { profile in
                if dirty { pendingProfile = profile; discarding = true } else { chooseProfile(profile) }
            })) {
                ForEach(["auto", Contracts.genericProfileId] + Contracts.builtinProfiles.keys.filter { $0 != Contracts.genericProfileId }.sorted(), id: \.self) { Text(AppStrings.profile($0)).tag($0) }
            }
            #else
            ByoGroup { ListRow(AppStrings.text("prompt.profile"), value: AppStrings.profile(model.settings.globals.languageProfile)) { profiles = true } }
            #endif
            if discarding {
                InlineConfirm(text: AppStrings.text("prompt.discardConfirm"), danger: true, confirm: {
                    draft = saved; discarding = false
                    if let profile = pendingProfile { chooseProfile(profile) } else { dismiss() }
                }, cancel: { discarding = false; pendingProfile = nil })
            }
            if !model.settings.globals.languagePromptEnabled { Note(text: AppStrings.text("prompt.disabled")) }
            if model.settings.globals.languageProfile == "auto" && Contracts.builtinProfiles[model.targetLang] == nil { Note(text: AppStrings.text("prompt.noProfile")) }
            Chip(title: dirty ? "prompt.unsaved" : saved == base ? "template.builtin" : "prompt.modified")
            DraftEditor(label: AppStrings.format("prompt.for", ["language": AppStrings.profile(id)]), text: $draft).disabled(!model.settings.globals.languagePromptEnabled)
            if draft.utf16.count > Contracts.limits.maxProfileText {
                Text(AppStrings.format("prompt.limit", ["n": String(Contracts.limits.maxProfileText)])).foregroundStyle(ByoColor.error)
                    #if os(macOS)
                    .textSelection(.enabled)
                    #endif
            }
            Note(text: AppStrings.text("prompt.order"))
            ViewThatFits {
                HStack { saveButtons }
                VStack(alignment: .leading) { saveButtons }
            }
            if resetting {
                InlineConfirm(text: AppStrings.text("prompt.resetConfirm"), confirm: { Task { if await model.updateSettings({ [id] in $0.profileOverrides[id] = nil }) { draft = base; resetting = false } } }, cancel: { resetting = false })
            } else { ByoButton("prompt.reset", kind: .text) { resetting = true }.disabled(saved == base && !dirty) }
        }
        .onAppear { if draftID != id { draftID = id; draft = saved } }
        #if os(macOS)
        .modifier(MacSettingsNavigation(cancelAction: !discarding && !resetting, back: { if dirty { pendingProfile = nil; discarding = true } else { dismiss() } }))
        #else
        .navigationBarBackButtonHidden(dirty)
        .toolbar {
            if dirty {
                ToolbarItem(placement: .topBarLeading) {
                    Button { pendingProfile = nil; discarding = true } label: { Label(AppStrings.text("settings.title"), systemImage: "chevron.left") }
                }
            }
        }
        .sheet(isPresented: $profiles) {
            ByoBottomSheet("prompt.profile", close: { profiles = false }) {
                ByoGroup { ForEach(["auto", Contracts.genericProfileId] + Contracts.builtinProfiles.keys.filter { $0 != Contracts.genericProfileId }.sorted(), id: \.self) { profile in
                    ListRow(AppStrings.profile(profile), selected: model.settings.globals.languageProfile == profile, disclosure: false) {
                        profiles = false
                        guard profile != model.settings.globals.languageProfile else { return }
                        if dirty { pendingProfile = profile; discarding = true } else { chooseProfile(profile) }
                    }
                } }
            }
        }
        #endif
    }
    @ViewBuilder private var saveButtons: some View {
        ByoButton("common.save") { Task { if await model.saveProfile(id: id, text: draft) { draft = saved } } }.disabled(!dirty || draft.utf16.count > Contracts.limits.maxProfileText || !model.settings.globals.languagePromptEnabled)
            #if os(macOS)
            .keyboardShortcut(.defaultAction)
            #endif
        ByoButton("prompt.discard") { draft = saved }.disabled(!dirty)
    }
    private func chooseProfile(_ value: String) { Task {
        if await model.updateSettings({ $0.globals.languageProfile = value }) { draftID = id; draft = saved }
        pendingProfile = nil
    } }
}
