import Foundation

public enum CompanionConnectionState: String, Codable, Sendable {
    case connected = "Connected"
    case phoneAbsentCached = "PhoneAbsentCached"
    case offline = "Offline"
    case stale = "Stale"
    case locked = "Locked"
    case authExpired = "AuthExpired"
    case unavailable = "Unavailable"
}

public struct WristDueItem: Identifiable, Codable, Sendable {
    public let id: String
    public let title: String
    public let detailText: String
    public let dueDateIso: String?
    public let isUrgent: Bool

    public init(id: String, title: String, detailText: String, dueDateIso: String?, isUrgent: Bool) {
        self.id = id
        self.title = title
        self.detailText = detailText
        self.dueDateIso = dueDateIso
        self.isUrgent = isUrgent
    }
}

public struct WristGlanceSnapshot: Codable, Sendable {
    public let connectionState: CompanionConnectionState
    public let isStandaloneCapable: Bool
    public let isLocked: Bool
    public let areAmountsRevealed: Bool
    public let headlineStatus: String
    public let netFlowDisplay: String
    public let committedObligationsDisplay: String
    public let activeAlertCount: Int
    public let dueItems: [WristDueItem]
    public let actionPrompt: String
    public let capturedAtUtcIso: String

    public static let maskedPlaceholder = "••••"

    public static func lockedDefault(at date: Date = Date()) -> WristGlanceSnapshot {
        let formatter = ISO8601DateFormatter()
        return WristGlanceSnapshot(
            connectionState: .locked,
            isStandaloneCapable: false,
            isLocked: true,
            areAmountsRevealed: false,
            headlineStatus: "Unlock Kanakkupilla on companion iPhone to view amounts.",
            netFlowDisplay: maskedPlaceholder,
            committedObligationsDisplay: maskedPlaceholder,
            activeAlertCount: 0,
            dueItems: [],
            actionPrompt: "Continue on iPhone",
            capturedAtUtcIso: formatter.string(from: date)
        )
    }
}

public struct WristQuickCaptureDraft: Codable, Sendable {
    public let handoffId: String
    public let amount: Double
    public let currencyCode: String
    public let transactionType: String
    public let categoryKey: String
    public let note: String
    public let requiresPhoneReviewConfirmation: Bool
    public let createdAtUtcIso: String

    public static func createValidated(
        amount: Double,
        currencyCode: String = "INR",
        transactionType: String = "Expense",
        categoryKey: String,
        note: String = "",
        now: Date = Date()
    ) -> WristQuickCaptureDraft? {
        guard amount.isFinite, amount > 0, amount <= 1_000_000_000 else {
            return nil
        }
        let cleanCategory = categoryKey.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !cleanCategory.isEmpty, cleanCategory.count <= 64 else {
            return nil
        }
        let cleanNote = String(note.trimmingCharacters(in: .whitespacesAndNewlines).prefix(160))
        let formatter = ISO8601DateFormatter()
        return WristQuickCaptureDraft(
            handoffId: UUID().uuidString,
            amount: (amount * 100).rounded() / 100,
            currencyCode: currencyCode,
            transactionType: transactionType,
            categoryKey: cleanCategory,
            note: cleanNote,
            requiresPhoneReviewConfirmation: true,
            createdAtUtcIso: formatter.string(from: now)
        )
    }
}

public struct DeviceContinuityEnvelope: Codable, Sendable {
    public let schemaVersion: String
    public let appId: String
    public let routeKey: String
    public let selectionId: String?
    public let cursorAnchor: String?
    public let sourceFormFactor: String
    public let capturedAtUtc: String

    public init(routeKey: String = "watch/watchos", selectionId: String? = nil, cursorAnchor: String? = nil, date: Date = Date()) {
        let formatter = ISO8601DateFormatter()
        self.schemaVersion = "1"
        self.appId = "kanakkupilla"
        self.routeKey = routeKey
        self.selectionId = selectionId
        self.cursorAnchor = cursorAnchor
        self.sourceFormFactor = "Watch"
        self.capturedAtUtc = formatter.string(from: date)
    }
}
