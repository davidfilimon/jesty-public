import SwiftUI

/// Internet radio, mirroring the web page: search, a country filter, genre
/// quick-picks and a two-column station grid. Nothing is saved to the library;
/// tapping a station starts the live stream in the shared player.
struct RadioView: View {
    @EnvironmentObject private var session: Session
    @EnvironmentObject private var player: PlayerModel

    @State private var query = ""
    @FocusState private var searchFocused: Bool
    @State private var country = ""
    @State private var tag = ""
    @State private var stations: [RadioStation] = []
    @State private var countries: [RadioCountry] = []
    @State private var isLoading = true
    @State private var errorMessage: String?
    @State private var searchTask: Task<Void, Never>?

    private let genres = [
        "pop", "rock", "jazz", "classical", "electronic", "dance", "hip hop", "news",
        "talk", "chillout", "ambient", "metal", "folk", "blues", "country", "reggae",
        "latin", "soul", "funk", "house", "techno", "oldies", "top 40",
    ]

    private var selectedCountryName: String {
        countries.first { $0.code == country }?.name ?? "All countries"
    }

    private var activeStationId: String? {
        player.isRadio ? player.radioStation?.id : nil
    }

    private var searchQuery: String {
        query.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private var isSearching: Bool {
        !searchQuery.isEmpty
    }

    var body: some View {
        NavigationStack {
            VStack(spacing: 0) {
                if !isSearching {
                    JestyPageHeader(title: "Radio") {
                        JestyProfileButton()
                    }
                }

                searchBar

                ScrollView {
                    VStack(alignment: .leading, spacing: 14) {
                        if !isSearching {
                            filterBar
                            genreChips
                        }
                        content
                    }
                    .padding(.horizontal, 16)
                    .padding(.top, 2)
                    .padding(.bottom, 28)
                }
                .scrollDismissesKeyboard(.interactively)
                .refreshable {
                    await loadStations()
                }
            }
            .background(Theme.background.ignoresSafeArea())
            .toolbar(.hidden, for: .navigationBar)
            .task {
                async let listLoad: Void = loadCountries()
                async let stationsLoad: Void = loadStations()
                _ = await (listLoad, stationsLoad)
            }
            .onChange(of: query) { _, _ in
                scheduleSearch()
            }
            .onDisappear {
                searchTask?.cancel()
            }
        }
    }

    private var searchBar: some View {
        HStack(spacing: 10) {
            JestySearchField(
                placeholder: "Stations, cities, genres",
                text: $query,
                isFocused: $searchFocused
            )
            if isSearching {
                Button("Cancel") {
                    query = ""
                    searchFocused = false
                }
                .font(.subheadline.weight(.semibold))
                .foregroundStyle(Theme.accent)
                .buttonStyle(.plain)
                .accessibilityLabel("Cancel search")
            }
        }
        .padding(.horizontal, 16)
        .padding(.top, isSearching ? 10 : 2)
        .padding(.bottom, 8)
        .background(Theme.background)
    }

    private var filterBar: some View {
        HStack(spacing: 8) {
            Menu {
                Button("All countries") { setCountry("") }
                ForEach(countries) { item in
                    Button("\(item.name) (\(item.stationCount))") { setCountry(item.code) }
                }
            } label: {
                HStack(spacing: 6) {
                    Image(systemName: "globe")
                        .font(.system(size: 12, weight: .semibold))
                    Text(selectedCountryName)
                        .font(.caption.weight(.semibold))
                        .lineLimit(1)
                    Image(systemName: "chevron.down")
                        .font(.system(size: 9, weight: .bold))
                        .opacity(0.6)
                }
                .foregroundStyle(country.isEmpty ? Theme.text : Theme.accent)
                .padding(.horizontal, 12)
                .frame(height: 34)
                .background(Theme.surface, in: Capsule())
                .overlay(Capsule().stroke(Theme.line, lineWidth: 0.5))
            }
            Spacer(minLength: 0)
        }
    }

    private var genreChips: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 8) {
                ForEach(genres, id: \.self) { genre in
                    Button {
                        setTag(tag == genre ? "" : genre)
                    } label: {
                        Text(genre.capitalized)
                            .font(.caption.weight(.semibold))
                            .foregroundStyle(tag == genre ? .white : Theme.secondary)
                            .padding(.horizontal, 12)
                            .frame(height: 30)
                            .background(tag == genre ? Theme.accent : Theme.surface, in: Capsule())
                            .overlay(
                                Capsule().stroke(tag == genre ? .clear : Theme.line, lineWidth: 0.5)
                            )
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel("Filter by \(genre)")
                }
            }
            .padding(.vertical, 1)
        }
    }

    @ViewBuilder
    private var content: some View {
        if let errorMessage {
            EmptyStateView(
                icon: "wifi.exclamationmark",
                title: "Radio unavailable",
                message: errorMessage
            )
        } else if isLoading && stations.isEmpty {
            ProgressView()
                .tint(Theme.accent)
                .frame(maxWidth: .infinity)
                .padding(.top, 40)
        } else if stations.isEmpty {
            EmptyStateView(
                icon: "dot.radiowaves.left.and.right",
                title: "No stations found",
                message: "Try another name, or clear the country and genre filters."
            )
        } else {
            LazyVGrid(
                columns: [
                    GridItem(.flexible(), spacing: 14),
                    GridItem(.flexible(), spacing: 14),
                ],
                spacing: 18
            ) {
                ForEach(stations) { station in
                    RadioCard(station: station, isActive: station.id == activeStationId) {
                        Task { await player.playRadio(station, session: session) }
                    }
                }
            }
        }
    }

    private func scheduleSearch() {
        searchTask?.cancel()
        let trimmed = query.trimmingCharacters(in: .whitespacesAndNewlines)
        searchTask = Task {
            if !trimmed.isEmpty {
                try? await Task.sleep(for: .milliseconds(350))
            }
            guard !Task.isCancelled else {
                return
            }
            await loadStations()
        }
    }

    private func setCountry(_ code: String) {
        country = code
        Task { await loadStations() }
    }

    private func setTag(_ value: String) {
        tag = value
        Task { await loadStations() }
    }

    @MainActor
    private func loadCountries() async {
        do {
            let items = try await session.authorized { api, token in
                try await api.radioCountries(token: token)
            }
            countries = items
        } catch {
            // The country list is optional; search still works without it.
        }
    }

    @MainActor
    private func loadStations() async {
        isLoading = true
        errorMessage = nil
        do {
            let items = try await session.authorized { api, token in
                try await api.radioStations(
                    query: query,
                    country: country,
                    tag: tag,
                    token: token
                )
            }
            guard !Task.isCancelled else {
                return
            }
            stations = items
            isLoading = false
        } catch {
            guard !Task.isCancelled else {
                return
            }
            errorMessage = error.localizedDescription
            isLoading = false
        }
    }
}

private struct RadioCard: View {
    let station: RadioStation
    let isActive: Bool
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            VStack(alignment: .leading, spacing: 6) {
                ZStack(alignment: .bottomTrailing) {
                    RadioStationArt(station: station, isActive: isActive)
                    badge
                }
                Text(station.name)
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(isActive ? Theme.accent : Theme.text)
                    .lineLimit(1)
                Text(station.meta.isEmpty ? "Internet radio" : station.meta)
                    .font(.caption2)
                    .foregroundStyle(Theme.secondary)
                    .lineLimit(1)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel("Play \(station.name)")
    }

    @ViewBuilder
    private var badge: some View {
        if isActive {
            Text("LIVE")
                .font(.system(size: 9, weight: .bold))
                .foregroundStyle(.white)
                .padding(.horizontal, 6)
                .padding(.vertical, 3)
                .background(Theme.accent, in: Capsule())
                .padding(6)
        } else {
            Image(systemName: "play.fill")
                .font(.system(size: 11, weight: .bold))
                .foregroundStyle(.white)
                .frame(width: 28, height: 28)
                .background(Theme.accent, in: Circle())
                .padding(6)
        }
    }
}

private struct RadioStationArt: View {
    let station: RadioStation
    let isActive: Bool

    var body: some View {
        // The clear square gives the card its width from the grid column; the
        // AsyncImage only fills that square. Putting the image directly in a ZStack
        // let logo dimensions leak into layout and made cards overlap on iOS.
        Color.clear
            .aspectRatio(1, contentMode: .fit)
            .background(Theme.surfaceElevated)
            .overlay {
                AsyncImage(url: station.favicon.flatMap { URL(string: $0) }) { phase in
                    switch phase {
                    case .success(let image):
                        image.resizable().scaledToFill()
                    case .failure:
                        placeholder
                    default:
                        placeholder
                    }
                }
            }
            .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 12, style: .continuous)
                    .stroke(isActive ? Theme.accent : Theme.line, lineWidth: isActive ? 2 : 0.5)
            )
    }

    private var placeholder: some View {
        Image(systemName: "dot.radiowaves.left.and.right")
            .font(.system(size: 26))
            .foregroundStyle(Theme.muted)
    }
}
