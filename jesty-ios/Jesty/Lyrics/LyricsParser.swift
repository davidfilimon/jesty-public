import Foundation

struct LyricLine: Identifiable {
    let id = UUID()
    let time: Double
    let text: String
}

enum LyricsParser {
    static func parse(_ input: String) -> [LyricLine] {
        var parsed: [(time: Double, text: String)] = []
        var offset: Double = 0

        for rawLine in input.split(separator: "\n", omittingEmptySubsequences: false) {
            var line = rawLine.trimmingCharacters(in: .whitespaces)
            if line.isEmpty {
                continue
            }

            if line.lowercased().hasPrefix("[offset:") {
                if let close = line.firstIndex(of: "]") {
                    let value = line[line.index(line.startIndex, offsetBy: 8)..<close]
                    offset = (Double(value.trimmingCharacters(in: .whitespaces)) ?? 0) / 1000
                }
                continue
            }

            var times: [Double] = []
            while line.hasPrefix("["), let close = line.firstIndex(of: "]") {
                let tag = String(line[line.index(after: line.startIndex)..<close])
                guard let time = timestamp(tag) else {
                    break
                }
                times.append(time)
                line = String(line[line.index(after: close)...])
                    .trimmingCharacters(in: .whitespaces)
            }

            guard !times.isEmpty else {
                continue
            }

            let text = line
                .replacingOccurrences(of: "<[^>]+>", with: "", options: .regularExpression)
                .trimmingCharacters(in: .whitespaces)

            for time in times {
                parsed.append((max(0, time + offset), text))
            }
        }

        return parsed
            .sorted { $0.time < $1.time }
            .map { LyricLine(time: $0.time, text: $0.text) }
    }

    private static func timestamp(_ tag: String) -> Double? {
        let parts = tag.split(separator: ":", maxSplits: 1)
        guard parts.count == 2, let minutes = Double(parts[0]) else {
            return nil
        }

        let secondsPart = parts[1].replacingOccurrences(of: ",", with: ".")
        let pieces = secondsPart.split(separator: ".", maxSplits: 1)
        guard let seconds = Double(pieces[0]) else {
            return nil
        }

        var fraction = 0.0
        if pieces.count == 2 {
            let digits = String(pieces[1].prefix(3))
            fraction = (Double(digits) ?? 0) / pow(10, Double(digits.count))
        }

        return minutes * 60 + seconds + fraction
    }
}
