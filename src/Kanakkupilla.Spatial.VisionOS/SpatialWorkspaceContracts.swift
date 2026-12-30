import Foundation

public struct SpatialCategoryItem: Identifiable, Hashable, Codable, Sendable {
    public let id: String
    public let categoryName: String
    public let amountDisplay: String

    public init(id: String, categoryName: String, amountDisplay: String) {
        self.id = id
        self.categoryName = categoryName
        self.amountDisplay = amountDisplay
    }
}

public struct SpatialReportsWorkspaceState: Codable, Sendable {
    public let isLocked: Bool
    public let areAmountsRevealed: Bool
    public let periodLabel: String
    public let incomeDisplay: String
    public let expenseDisplay: String
    public let netDisplay: String
    public let completenessStatus: String
    public let categories: [SpatialCategoryItem]

    public static let maskedPlaceholder = "••••"

    public static let initialMasked = SpatialReportsWorkspaceState(
        isLocked: true,
        areAmountsRevealed: false,
        periodLabel: "Current Period",
        incomeDisplay: maskedPlaceholder,
        expenseDisplay: maskedPlaceholder,
        netDisplay: maskedPlaceholder,
        completenessStatus: "Unlock to view local household totals.",
        categories: []
    )
}
