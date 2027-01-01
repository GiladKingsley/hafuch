import AppKit
import ApplicationServices

/// What accessibility can tell us about the focused text box. Many apps tell us nothing; that is fine.
struct Field {
    var selection = ""
    var beforeCaret: String?

    /// Places where letters select or trigger things instead of being written. Not scroll areas: that is what Chrome and apps built on it
    /// call everything until something asks them to describe themselves properly.
    private static let notText: Set<String> = [kAXOutlineRole, kAXTableRole, kAXListRole, kAXBrowserRole, kAXGridRole, kAXRowRole, kAXCellRole, kAXButtonRole,
                                               kAXMenuRole, kAXMenuItemRole, kAXMenuBarRole, kAXCheckBoxRole, kAXRadioButtonRole, kAXPopUpButtonRole,
                                               kAXSliderRole, kAXImageRole, kAXWindowRole, kAXSheetRole, "AXWebArea"]

    /// Where typing goes right now: the app, and whether it is known not to be a text box.
    static func destination(timeout: Float) -> (app: String?, isText: Bool) {
        guard let element = focusedElement(timeout) else { return (NSWorkspace.shared.frontmostApplication?.bundleIdentifier, true) }
        var pid: pid_t = 0
        AXUIElementGetPid(element, &pid)
        let editable = copy(element, kAXSelectedTextRangeAttribute) != nil
        return (NSRunningApplication(processIdentifier: pid)?.bundleIdentifier, editable || !notText.contains(copy(element, kAXRoleAttribute) as? String ?? ""))
    }

    private static func focusedElement(_ timeout: Float) -> AXUIElement? {
        let system = AXUIElementCreateSystemWide()
        AXUIElementSetMessagingTimeout(system, timeout)
        guard let raw = copy(system, kAXFocusedUIElementAttribute), CFGetTypeID(raw) == AXUIElementGetTypeID() else { return nil }
        let element = raw as! AXUIElement
        AXUIElementSetMessagingTimeout(element, timeout)
        return element
    }

    static func focused(timeout: Float = 0.25) -> Field? {
        guard let element = focusedElement(timeout), let value = copy(element, kAXSelectedTextRangeAttribute), CFGetTypeID(value) == AXValueGetTypeID() else { return nil }
        var range = CFRange()
        guard AXValueGetValue(value as! AXValue, .cfRange, &range), range.location >= 0 else { return nil }

        var field = Field()
        if range.length > 0 { field.selection = copy(element, kAXSelectedTextAttribute) as? String ?? "" }
        let start = max(0, range.location - 800)
        var wanted = CFRange(location: start, length: range.location - start)
        var out: CFTypeRef?
        if wanted.length > 0, let parameter = AXValueCreate(.cfRange, &wanted),
           AXUIElementCopyParameterizedAttributeValue(element, kAXStringForRangeParameterizedAttribute as CFString, parameter, &out) == .success {
            field.beforeCaret = out as? String
        } else if let all = copy(element, kAXValueAttribute) as? NSString, all.length >= range.location {
            field.beforeCaret = all.substring(with: NSRange(location: start, length: range.location - start))
        }
        return field
    }

    /// The current line up to the caret.
    var line: String? { beforeCaret.map { String($0[($0.lastIndex(where: \.isNewline).map($0.index(after:)) ?? $0.startIndex)...]) } }

    private static func copy(_ element: AXUIElement, _ attribute: String) -> CFTypeRef? {
        var out: CFTypeRef?
        return AXUIElementCopyAttributeValue(element, attribute as CFString, &out) == .success ? out : nil
    }
}
