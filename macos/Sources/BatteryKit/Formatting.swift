import Foundation

/// French wording for times and states.
public enum Formatting {
    /// "à l'instant", "il y a 12 s", "il y a 5 min", "il y a 3 h", "hier à 22:14", "le 24 nov. à 22:14".
    public static func relative(_ date: Date, now: Date, calendar: Calendar = .current) -> String {
        let seconds = Int(now.timeIntervalSince(date).rounded())
        if seconds < 5 { return "à l'instant" }
        if seconds < 60 { return "il y a \(seconds) s" }
        let minutes = seconds / 60
        if minutes < 60 { return "il y a \(minutes) min" }
        let hours = minutes / 60
        if hours < 12 && calendar.isDate(date, inSameDayAs: now) { return "il y a \(hours) h" }
        return absolute(date, now: now, calendar: calendar)
    }

    /// "aujourd'hui à 22:14", "hier à 22:14", "le 24 nov. à 22:14".
    public static func absolute(_ date: Date, now: Date, calendar: Calendar = .current) -> String {
        let time = date.formatted(Date.FormatStyle(date: .omitted, time: .shortened).locale(Locale(identifier: "fr_FR")))
        if calendar.isDate(date, inSameDayAs: now) { return "aujourd'hui à \(time)" }
        if let yesterday = calendar.date(byAdding: .day, value: -1, to: now), calendar.isDate(date, inSameDayAs: yesterday) {
            return "hier à \(time)"
        }
        let day = date.formatted(Date.FormatStyle().day().month(.abbreviated).locale(Locale(identifier: "fr_FR")))
        return "le \(day) à \(time)"
    }

    /// "76 %" with the French narrow no-break space.
    public static func percent(_ value: Int) -> String { "\(value)\u{202F}%" }
}
