import Foundation
import StoreKit

private typealias Reply = @convention(c) (Int64, UnsafePointer<CChar>) -> Void

@MainActor private final class MembershipStore {
    static let shared = MembershipStore()
    private let periods: [String: Int] = ["litograph.vip.month": 1, "litograph.vip.quarter": 3, "litograph.vip.year": 12]
    private var reply: Reply?
    private var updates: Task<Void, Never>?

    func start(_ reply: @escaping Reply) {
        self.reply = reply
        guard updates == nil else { return }
        updates = Task {
            for await result in Transaction.updates {
                switch result {
                case .verified(let transaction) where periods[transaction.productID] != nil:
                    send(0, [:])
                    await transaction.finish()
                case .unverified(let transaction, _) where periods[transaction.productID] != nil:
                    send(0, [:])
                default: break
                }
            }
        }
    }

    private func products(_ ids: [String]) async throws -> [Product] {
        try await Product.products(for: ids).filter { item in
            guard item.type == .autoRenewable, let period = item.subscription?.subscriptionPeriod else { return false }
            switch period.unit {
            case .month: return periods[item.id] == period.value
            case .year: return periods[item.id] == period.value * 12
            default: return false
            }
        }
    }

    private func entitlement() async throws -> [String: Any] {
        var expires: Date?
        var unverifiable = false
        for await result in Transaction.currentEntitlements {
            switch result {
            case .verified(let item) where periods[item.productID] != nil && item.productType == .autoRenewable:
                guard item.revocationDate == nil, !item.isUpgraded, let end = item.expirationDate, end > Date() else { continue }
                expires = max(end, expires ?? end)
            case .unverified(let item, _) where periods[item.productID] != nil:
                unverifiable = true
            default: break
            }
        }
        if let expires { return ["expires": Int64(expires.timeIntervalSince1970 * 1000)] }
        if unverifiable { throw StoreError("Apple 尚未验证订阅交易。") }
        return ["expires": 0]
    }

    func perform(_ id: Int64, _ operation: String, _ productId: String) async {
        do {
            let response: [String: Any]
            switch operation {
            case "entitlement": response = try await entitlement()
            case "prices":
                let items = try await products(Array(periods.keys))
                response = Dictionary(uniqueKeysWithValues: items.map { ($0.id, $0.displayPrice) })
            case "restore":
                try await AppStore.sync()
                response = [:]
            case "purchase":
                guard periods[productId] != nil, let item = try await products([productId]).first else {
                    throw StoreError("此套餐暂时无法购买，请稍后重试。")
                }
                switch try await item.purchase() {
                case .success(.verified(let transaction)) where transaction.productID == productId:
                    send(0, [:])
                    await transaction.finish()
                    response = ["outcome": "purchased"]
                case .success: throw StoreError("Apple 尚未验证这笔交易。")
                case .pending: response = ["outcome": "pending"]
                case .userCancelled: response = ["outcome": "cancelled"]
                @unknown default: throw StoreError("未能确认付款状态。")
                }
            default: throw StoreError("无效的订阅操作。")
            }
            send(id, response)
        } catch { send(id, ["error": error.localizedDescription]) }
    }

    private func send(_ id: Int64, _ payload: [String: Any]) {
        guard let data = try? JSONSerialization.data(withJSONObject: payload) else { return }
        String(decoding: data, as: UTF8.self).withCString { reply?(id, $0) }
    }
}

private struct StoreError: LocalizedError {
    let errorDescription: String?
    init(_ message: String) { errorDescription = message }
}

@_cdecl("litograph_store_start")
public func storeStart(_ callback: @escaping @convention(c) (Int64, UnsafePointer<CChar>) -> Void) {
    DispatchQueue.main.async { MembershipStore.shared.start(callback) }
}

@_cdecl("litograph_store_request")
public func storeRequest(_ id: Int64, _ operation: UnsafePointer<CChar>, _ product: UnsafePointer<CChar>) {
    let op = String(cString: operation), productId = String(cString: product)
    DispatchQueue.main.async { Task { await MembershipStore.shared.perform(id, op, productId) } }
}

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
