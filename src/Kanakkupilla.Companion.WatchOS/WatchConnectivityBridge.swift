import Combine
import Foundation
#if canImport(WatchConnectivity)
import WatchConnectivity
#endif

@MainActor
public final class WatchConnectivityBridge: ObservableObject {
    @Published public private(set) var snapshot: WristGlanceSnapshot = .lockedDefault()
    @Published public private(set) var handoffStatus: String = ""
    @Published public private(set) var isRevealGranted: Bool = false

    public init() {}

    public func refreshFromCompanion(simulatedState: CompanionConnectionState? = nil) {
        let resolvedState: CompanionConnectionState
        if let simulatedState {
            resolvedState = simulatedState
        } else {
            #if canImport(WatchConnectivity)
            if WCSession.isSupported() && WCSession.default.isReachable {
                resolvedState = .connected
            } else {
                resolvedState = .phoneAbsentCached
            }
            #else
            resolvedState = .offline
            #endif
        }

        switch resolvedState {
        case .locked, .authExpired, .unavailable:
            isRevealGranted = false
            snapshot = WristGlanceSnapshot(
                connectionState: resolvedState,
                isStandaloneCapable: false,
                isLocked: true,
                areAmountsRevealed: false,
                headlineStatus: resolvedState == .authExpired
                    ? "Companion authentication expired. Unlock iPhone."
                    : "Unlock Kanakkupilla on companion iPhone to access protected balances.",
                netFlowDisplay: WristGlanceSnapshot.maskedPlaceholder,
                committedObligationsDisplay: WristGlanceSnapshot.maskedPlaceholder,
                activeAlertCount: 0,
                dueItems: [],
                actionPrompt: "Continue on iPhone",
                capturedAtUtcIso: WristGlanceSnapshot.lockedDefault().capturedAtUtcIso
            )
        case .phoneAbsentCached, .offline, .stale, .connected:
            let message = switch resolvedState {
            case .phoneAbsentCached: "Companion iPhone not nearby; showing cached masked status."
            case .offline: "Offline; cached companion snapshot shown."
            case .stale: "Snapshot older than 30 min; refresh on iPhone."
            default: isRevealGranted ? "Synced with iPhone (revealed)." : "Synced with iPhone (amounts masked)."
            }
            snapshot = WristGlanceSnapshot(
                connectionState: resolvedState,
                isStandaloneCapable: false,
                isLocked: false,
                areAmountsRevealed: isRevealGranted,
                headlineStatus: message,
                netFlowDisplay: WristGlanceSnapshot.maskedPlaceholder,
                committedObligationsDisplay: WristGlanceSnapshot.maskedPlaceholder,
                activeAlertCount: 0,
                dueItems: [],
                actionPrompt: "Continue on iPhone",
                capturedAtUtcIso: WristGlanceSnapshot.lockedDefault().capturedAtUtcIso
            )
        }
    }

    public func toggleExplicitReveal() {
        guard !snapshot.isLocked && snapshot.connectionState != .authExpired else {
            isRevealGranted = false
            return
        }
        isRevealGranted.toggle()
        refreshFromCompanion(simulatedState: snapshot.connectionState)
    }

    public func sendQuickCaptureHandoff(_ draft: WristQuickCaptureDraft) {
        let envelope = DeviceContinuityEnvelope(routeKey: "watch/watchos", selectionId: draft.handoffId, cursorAnchor: draft.categoryKey)
        guard let envelopeData = try? JSONEncoder().encode(envelope) else {
            handoffStatus = "Unable to encode continuity handoff."
            return
        }
        #if canImport(WatchConnectivity)
        if WCSession.isSupported() && WCSession.default.isReachable {
            WCSession.default.transferUserInfo(["continuityEnvelope": envelopeData])
            handoffStatus = "Uncommitted draft queued for iPhone review."
            return
        }
        #endif
        _ = envelopeData
        handoffStatus = "Companion unreachable; open Kanakkupilla on iPhone to complete entry."
    }
}
