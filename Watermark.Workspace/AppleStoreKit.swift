import Foundation
import StoreKit

private typealias Reply = @convention(c) (Int64, UnsafePointer<CChar>) -> Void

@available(iOS 15.0, macOS 12.0, *)
@MainActor private final class MembershipStore {
    static let shared = MembershipStore()
    #if os(iOS)
    private let periods = ["litograph.ios.vip.month": 1, "litograph.ios.vip.quarter": 3, "litograph.ios.vip.year": 12]
    #else
    private let periods = ["litograph.vip.month": 1, "litograph.vip.quarter": 3, "litograph.vip.year": 12]
    #endif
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

    private func entitlement(_ accountToken: UUID?) async throws -> [String: Any] {
        var expires: Date?
        var transactions: [String] = []
        var unverifiable = false
        for await result in Transaction.currentEntitlements {
            switch result {
            case .verified(let item) where periods[item.productID] != nil && item.productType == .autoRenewable:
                guard item.revocationDate == nil, !item.isUpgraded, let end = item.expirationDate, end > Date() else { continue }
                if item.appAccountToken == nil || item.appAccountToken == accountToken {
                    expires = max(end, expires ?? end)
                }
                transactions.append(result.jwsRepresentation)
            case .unverified(let item, _) where periods[item.productID] != nil:
                unverifiable = true
            default: break
            }
        }
        if expires == nil && transactions.isEmpty && unverifiable { throw StoreError("Apple 尚未验证订阅交易。") }
        return ["expires": expires.map { Int64($0.timeIntervalSince1970 * 1000) } ?? 0, "transactions": transactions]
    }

    func perform(_ id: Int64, _ operation: String, _ productId: String, _ accountToken: UUID?) async {
        do {
            let response: [String: Any]
            switch operation {
            case "entitlement": response = try await entitlement(accountToken)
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
                let options: Set<Product.PurchaseOption> = accountToken.map { [.appAccountToken($0)] } ?? []
                switch try await item.purchase(options: options) {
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
    if #available(iOS 15.0, macOS 12.0, *) {
        DispatchQueue.main.async { MembershipStore.shared.start(callback) }
    }
}

@_cdecl("litograph_store_request")
public func storeRequest(_ id: Int64, _ operation: UnsafePointer<CChar>, _ product: UnsafePointer<CChar>, _ account: UnsafePointer<CChar>) {
    if #available(iOS 15.0, macOS 12.0, *) {
        let op = String(cString: operation), productId = String(cString: product)
        let token = UUID(uuidString: String(cString: account))
        DispatchQueue.main.async { Task { await MembershipStore.shared.perform(id, op, productId, token) } }
    }
}
