import SwiftUI

@main
public struct KanakkupillaVisionApp: App {
    @State private var workspace = SpatialReportsWorkspaceState.initialMasked
    @State private var revealAmounts = false

    public init() {}

    public var body: some Scene {
        WindowGroup(id: "reports-workspace") {
            SpatialReportsWorkspaceView(
                workspace: $workspace,
                revealAmounts: $revealAmounts
            )
        }
        .defaultSize(width: 1280, height: 720)

        WindowGroup(id: "transactions-detail", for: String.self) { $categoryId in
            SpatialTransactionDetailView(categoryId: categoryId ?? "all")
        }
        .defaultSize(width: 640, height: 680)
    }
}

public struct SpatialReportsWorkspaceView: View {
    @Binding var workspace: SpatialReportsWorkspaceState
    @Binding var revealAmounts: Bool
    @Environment(\.openWindow) private var openWindow
    @Environment(\.scenePhase) private var scenePhase
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    public var body: some View {
        NavigationSplitView {
            List(workspace.categories) { item in
                Button {
                    openWindow(id: "transactions-detail", value: item.id)
                } label: {
                    HStack {
                        Text(item.categoryName)
                        Spacer()
                        Text(revealAmounts && !workspace.isLocked ? item.amountDisplay : SpatialReportsWorkspaceState.maskedPlaceholder)
                            .monospacedDigit()
                    }
                    .frame(minHeight: 48)
                }
            }
            .navigationTitle("Categories")
        } detail: {
            ScrollView {
                VStack(alignment: .leading, spacing: 24) {
                    Text("Kanakkupilla Reports")
                        .font(.largeTitle)
                    Text(workspace.completenessStatus)
                        .foregroundStyle(.secondary)

                    HStack(spacing: 24) {
                        metricCard(title: "Recorded income", value: workspace.incomeDisplay)
                        metricCard(title: "Recorded expense", value: workspace.expenseDisplay)
                        metricCard(title: "Net result", value: workspace.netDisplay)
                    }
                }
                .padding(24)
            }
            .glassBackgroundEffect()
            .ornament(attachmentAnchor: .scene(.bottom)) {
                HStack(spacing: 16) {
                    Button(revealAmounts ? "Mask amounts" : "Reveal amounts") {
                        revealAmounts.toggle()
                    }
                    .frame(minHeight: 48)

                    Button("Open transactions window") {
                        openWindow(id: "transactions-detail", value: "all")
                    }
                    .frame(minHeight: 48)
                }
                .padding(.horizontal, 16)
                .padding(.vertical, 10)
                .glassBackgroundEffect()
            }
        }
        .onChange(of: scenePhase) { _, newPhase in
            if newPhase != .active {
                revealAmounts = false
            }
        }
        .animation(reduceMotion ? nil : .default, value: revealAmounts)
    }

    @ViewBuilder
    private func metricCard(title: String, value: String) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(title)
                .font(.caption)
                .foregroundStyle(.secondary)
            Text(revealAmounts && !workspace.isLocked ? value : SpatialReportsWorkspaceState.maskedPlaceholder)
                .font(.title2.monospacedDigit())
        }
        .padding(20)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 32))
    }
}

public struct SpatialTransactionDetailView: View {
    public let categoryId: String

    public init(categoryId: String) {
        self.categoryId = categoryId
    }

    public var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text("Linked Transactions Detail")
                .font(.title)
            Text("Filter anchor: \(categoryId)")
                .foregroundStyle(.secondary)
            Spacer()
        }
        .padding(24)
        .glassBackgroundEffect()
    }
}
