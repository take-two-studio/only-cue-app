// Prints the apps whose floating windows cover part of the main display (#865).
//
// XCUITest cannot click through a window that stays above the app under test,
// such as a drop-down terminal. Ordinary windows are layer 0 and do not matter:
// OnlyCue comes to the front of those. The size limit ignores menu bar items.
import CoreGraphics
import Foundation

// "Screenshot" is a full-screen macOS overlay that lets clicks through.
let systemOwners: Set = ["Window Server", "Dock", "Control Center", "Notification Center", "Screenshot"]
let screen = CGDisplayBounds(CGMainDisplayID())
let options: CGWindowListOption = [.optionOnScreenOnly, .excludeDesktopElements]
let windows = CGWindowListCopyWindowInfo(options, kCGNullWindowID) as? [[CFString: Any]] ?? []

var owners: Set<String> = []
for window in windows {
    guard let layer = window[kCGWindowLayer] as? Int, layer > 0,
          let alpha = window[kCGWindowAlpha] as? Double, alpha > 0,
          let owner = window[kCGWindowOwnerName] as? String, !systemOwners.contains(owner),
          let dictionary = window[kCGWindowBounds] as? NSDictionary,
          let bounds = CGRect(dictionaryRepresentation: dictionary) else { continue }
    let covered = bounds.intersection(screen)
    if covered.width > 100, covered.height > 100 { owners.insert(owner) }
}
owners.sorted().forEach { print($0) }
