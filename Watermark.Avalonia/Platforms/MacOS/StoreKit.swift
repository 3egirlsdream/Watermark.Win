import Foundation

// Persist only the folders chosen by the user for a gallery. The security scope
// has to stay open while the file-based gallery and its thumbnails are in use.
@MainActor private final class GalleryScopes {
    static let shared = GalleryScopes()
    private let key = "Litograph.GalleryBookmarks"
    private var open: [String: URL] = [:]
    private var saved: [String: Data] { UserDefaults.standard.dictionary(forKey: key) as? [String: Data] ?? [:] }

    func remember(_ url: URL) {
        let path = url.standardizedFileURL.path
        let started = open[path] == nil && url.startAccessingSecurityScopedResource()
        if started { open[path] = url }
        guard let data = try? url.bookmarkData(options: .withSecurityScope, includingResourceValuesForKeys: nil, relativeTo: nil) else { return }
        var bookmarks = saved
        bookmarks[path] = data
        UserDefaults.standard.set(bookmarks, forKey: key)
    }

    func restore() {
        for (path, data) in saved where open[path] == nil {
            var stale = false
            if let url = try? URL(resolvingBookmarkData: data, options: [.withSecurityScope, .withoutUI], relativeTo: nil, bookmarkDataIsStale: &stale),
               url.startAccessingSecurityScopedResource() {
                open[path] = url
                if stale { remember(url) }
            }
        }
    }
}

@_cdecl("litograph_gallery_restore")
@MainActor public func galleryRestore() { GalleryScopes.shared.restore() }

@_cdecl("litograph_gallery_remember")
@MainActor public func galleryRemember(_ path: UnsafePointer<CChar>, _ directory: Int32) {
    GalleryScopes.shared.remember(URL(fileURLWithPath: String(cString: path), isDirectory: directory != 0))
}
