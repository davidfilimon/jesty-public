import Foundation
import UIKit

/// Follows the server's library jobs (the metadata lookup and the audio
/// analysis) so the app can show a progress bar from any tab and report what the
/// last lookup changed.
@MainActor
final class MetadataStore: ObservableObject {
    @Published private(set) var status: GenreLookupStatus?
    @Published private(set) var analysis: AudioAnalysisStatus?
    @Published private(set) var notice: String?
    @Published private(set) var errorMessage: String?
    @Published private(set) var starting = false

    /// Called once when a run finishes, so the library and Home can reload.
    var onFinished: (() -> Void)?

    private var pollTask: Task<Void, Never>?
    private var session: Session?
    private var hasBaseline = false
    private var lastFinishedAt: Date?
    private var hasAnalysisBaseline = false
    private var lastAnalysisFinishedAt: Date?
    private var noticeTask: Task<Void, Never>?
    /// A running lookup the admin hid. The status stays around so imports stay
    /// blocked; only the banner is hidden.
    @Published private(set) var isHidden = false
    @Published private(set) var isAnalysisHidden = false

    var isRunning: Bool { status?.running == true }
    var analysisRunning: Bool { analysis?.running == true }
    var showsBanner: Bool {
        (analysisRunning && !isAnalysisHidden) || (isRunning && !isHidden) || notice != nil
    }
    var matches: [GenreMatch] { status?.matches ?? [] }

    func attach(_ session: Session) {
        self.session = session
        guard pollTask == nil else { return }
        pollTask = Task { [weak self] in
            // Let Home and Library finish their cold-start requests first.
            try? await Task.sleep(for: .milliseconds(1500))
            while !Task.isCancelled {
                guard let self else { return }
                if UIApplication.shared.applicationState != .background {
                    await self.refresh()
                }
                let delay: Duration = self.isRunning || self.analysisRunning
                    ? .seconds(2)
                    : .seconds(20)
                try? await Task.sleep(for: delay)
            }
        }
    }

    func reset() {
        pollTask?.cancel()
        pollTask = nil
        noticeTask?.cancel()
        noticeTask = nil
        session = nil
        status = nil
        analysis = nil
        notice = nil
        errorMessage = nil
        hasBaseline = false
        lastFinishedAt = nil
        hasAnalysisBaseline = false
        lastAnalysisFinishedAt = nil
        isHidden = false
        isAnalysisHidden = false
    }

    func dismissNotice() {
        noticeTask?.cancel()
        noticeTask = nil
        notice = nil
    }

    func dismiss() {
        if analysisRunning {
            isAnalysisHidden = true
            return
        }
        if let status, status.running {
            isHidden = true
            return
        }
        dismissNotice()
    }

    /// The profile page starts and polls the analysis itself; handing the status
    /// here makes the global bar appear immediately instead of on the next poll.
    func adoptAnalysis(_ next: AudioAnalysisStatus?) {
        applyAnalysis(next)
    }

    func refresh() async {
        guard let session, session.tokens?.role == "admin" else { return }
        do {
            let next = try await session.authorized { api, token in
                try await api.genreLookup(token: token)
            }
            apply(next)
            errorMessage = nil
        } catch {
            // The bar is a convenience; a failed poll must not interrupt playback.
        }
        do {
            let next = try await session.authorized { api, token in
                try await api.audioAnalysis(token: token)
            }
            applyAnalysis(next)
        } catch {
            // Read the two jobs independently: one failing must not hide the other.
        }
    }

    func startLookup() async {
        guard let session else { return }
        starting = true
        errorMessage = nil
        do {
            let next = try await session.authorized { api, token in
                try await api.startGenreLookup(token: token)
            }
            apply(next)
        } catch {
            errorMessage = error.localizedDescription
        }
        starting = false
    }

    private func apply(_ next: GenreLookupStatus?) {
        guard let next else {
            // The server forgets a job shortly after it ends, and a server restart
            // or a backgrounded app can miss the final poll. Keeping the last
            // running status would leave the button and banner stuck on "Fetching…"
            // forever, so a null answer clears it instead.
            if let stale = status {
                status = nil
                errorMessage = nil
                if stale.running {
                    isHidden = false
                    onFinished?()
                }
            }
            return
        }
        if !next.running {
            // The completion notice brings the banner back even if the progress
            // was hidden while the lookup ran.
            isHidden = false
        }
        status = next

        // Whatever had already finished when the app opened is old news.
        if !hasBaseline {
            hasBaseline = true
            lastFinishedAt = next.finishedAt
            return
        }

        guard next.running == false, let finishedAt = next.finishedAt else { return }
        guard finishedAt != lastFinishedAt else { return }
        lastFinishedAt = finishedAt
        onFinished?()
        showNotice(next.message ?? "Every song already has a genre, an album and a clean title.")
    }

    private func applyAnalysis(_ next: AudioAnalysisStatus?) {
        if next?.running == false {
            isAnalysisHidden = false
        }
        analysis = next

        // Whatever had already finished when the app opened is old news, so the
        // first read only records the baseline.
        guard hasAnalysisBaseline else {
            hasAnalysisBaseline = true
            lastAnalysisFinishedAt = next?.finishedAt
            return
        }

        guard next?.running == false,
              let finishedAt = next?.finishedAt,
              finishedAt != lastAnalysisFinishedAt else {
            return
        }
        lastAnalysisFinishedAt = finishedAt
        onFinished?()
    }

    private func showNotice(_ message: String) {
        noticeTask?.cancel()
        notice = message
        noticeTask = Task { [weak self] in
            try? await Task.sleep(for: .seconds(12))
            guard !Task.isCancelled else { return }
            self?.notice = nil
        }
    }
}
