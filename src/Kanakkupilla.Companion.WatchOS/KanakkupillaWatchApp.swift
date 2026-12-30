import SwiftUI

@main
public struct KanakkupillaWatchApp: App {
    @StateObject private var bridge = WatchConnectivityBridge()

    public init() {}

    public var body: some Scene {
        WindowGroup {
            WristGlanceRootView(bridge: bridge)
        }
    }
}

public struct WristGlanceRootView: View {
    @ObservedObject var bridge: WatchConnectivityBridge
    @Environment(\.isLuminanceReduced) private var isLuminanceReduced
    @State private var quickAmountText: String = "250"
    @State private var selectedCategory: String = "groceries"

    public init(bridge: WatchConnectivityBridge) {
        self.bridge = bridge
    }

    public var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 10) {
                Text("Kanakkupilla")
                    .font(.headline)
                    .accessibilityAddTraits(.isHeader)

                if isLuminanceReduced {
                    Text("Private amounts hidden while dimmed")
                        .font(.footnote)
                        .foregroundStyle(.secondary)
                } else {
                    Text(bridge.snapshot.headlineStatus)
                        .font(.caption)
                        .foregroundStyle(.secondary)

                    HStack {
                        VStack(alignment: .leading, spacing: 2) {
                            Text("Monthly cash flow")
                                .font(.caption2)
                                .foregroundStyle(.secondary)
                            Text(bridge.snapshot.areAmountsRevealed ? bridge.snapshot.netFlowDisplay : WristGlanceSnapshot.maskedPlaceholder)
                                .font(.title3.monospacedDigit())
                        }
                        Spacer()
                    }
                    .padding(10)
                    .background(.ultraThinMaterial, in: RoundedRectangle(cornerRadius: 10))

                    Button(bridge.snapshot.areAmountsRevealed ? "Hide amounts" : "Reveal amounts") {
                        bridge.toggleExplicitReveal()
                    }
                    .frame(minHeight: 40)

                    Button("Continue on iPhone") {
                        if let amount = Double(quickAmountText),
                           let draft = WristQuickCaptureDraft.createValidated(amount: amount, categoryKey: selectedCategory) {
                            bridge.sendQuickCaptureHandoff(draft)
                        }
                    }
                    .frame(minHeight: 40)

                    if !bridge.handoffStatus.isEmpty {
                        Text(bridge.handoffStatus)
                            .font(.caption2)
                    }
                }
            }
            .padding(10)
        }
        .onAppear {
            bridge.refreshFromCompanion()
        }
    }
}
