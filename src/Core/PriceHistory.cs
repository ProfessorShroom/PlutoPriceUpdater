using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

// Copyright © Charlie Howard 2025-2026 All rights reserved

namespace PlutoPrice_Updater.Core
{
    public sealed record HistoryPoint(DateTime Date, decimal Value);

    public sealed record HistoryCard(string Key, string Name, string Details);

    public sealed record PriceMove(HistoryCard Card, decimal Old, decimal New)
    {
        public decimal Change => New - Old;
        public decimal? Percent => Old == 0 ? null : Change / Old * 100;
    }

    public sealed class PriceHistory
    {
        private sealed record Snapshot(DateTime Date, decimal Value, Dictionary<string, decimal> Prices);

        private readonly List<Snapshot> _snapshots = new();
        private readonly Dictionary<string, HistoryCard> _cards = new();

        private const string Schema = """
            CREATE TABLE IF NOT EXISTS snapshots (
                id       INTEGER PRIMARY KEY,
                sheet    TEXT NOT NULL,
                day      TEXT NOT NULL,
                currency TEXT NOT NULL,
                gbp      TEXT,
                usd      TEXT,
                value    TEXT NOT NULL,
                UNIQUE (sheet, day)
            );
            CREATE TABLE IF NOT EXISTS cards (
                id      INTEGER PRIMARY KEY,
                key     TEXT NOT NULL UNIQUE,
                name    TEXT NOT NULL,
                details TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS prices (
                snapshot_id INTEGER NOT NULL,
                card_id     INTEGER NOT NULL,
                price       TEXT NOT NULL,
                PRIMARY KEY (snapshot_id, card_id)
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS past_prices (
                sheet TEXT NOT NULL,
                month TEXT NOT NULL,
                key   TEXT NOT NULL,
                PRIMARY KEY (sheet, month, key)
            ) WITHOUT ROWID;
            """;

        public static string DefaultPath => Path.Combine(AppConfig.GetConfigDirectory(), "history.db");

        public IReadOnlyList<HistoryCard> Cards =>
            _snapshots.Count == 0 ? Array.Empty<HistoryCard>()
                : _snapshots[^1].Prices.Keys.Select(k => _cards[k]).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(c => c.Details, StringComparer.CurrentCultureIgnoreCase).ToList();

        private static SqliteConnection Open(string path)
        {
            var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
            conn.Open();
            Run(conn, Schema);
            return conn;
        }

        private static SqliteCommand Command(SqliteConnection conn, string sql, params (string Name, object? Value)[] values)
        {
            var command = conn.CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in values)
                command.Parameters.AddWithValue(name, value is decimal d ? d.ToString(CultureInfo.InvariantCulture) : value ?? DBNull.Value);
            return command;
        }

        private static void Run(SqliteConnection conn, string sql, params (string Name, object? Value)[] values)
        {
            using var command = Command(conn, sql, values);
            command.ExecuteNonQuery();
        }

        private static string SheetKey(string workbookPath)
        {
            string full = Path.GetFullPath(workbookPath);
            return OperatingSystem.IsWindows() ? full.ToLowerInvariant() : full;
        }

        internal static string CardKey(CardEntry card) => Describe(card).Key;

        private static HistoryCard Describe(CardEntry card)
        {
            string owned = card.Edition.Trim();
            string edition = owned.Length == 0 || owned == "✔" || CollectionReader.IsCross(owned) ? card.EditionWanted.Trim() : owned;
            if (edition == "✔")
                edition = "";
            string key = string.Join('\u001f', card.CardmarketId?.ToString() ?? $"t{card.TcgplayerId}", card.Name, card.SetCode, card.Rarity, edition).ToLowerInvariant();
            string name = card.Name.Length > 0 ? card.Name : card.SetCode.Length > 0 ? card.SetCode : $"Card {card.CardmarketId}";
            string details = string.Join(" · ", new[] { card.Name.Length > 0 ? card.SetCode : card.SetName, card.Rarity, edition }.Where(s => s.Length > 0));
            return new HistoryCard(key, name, details);
        }

        public static void Record(string databasePath, string workbookPath, DateTime day, CurrencyMode currency,
            IReadOnlyDictionary<string, decimal>? rates, IReadOnlyList<CardEntry> cards, decimal? collectionValue = null)
        {
            using var conn = Open(databasePath);
            using var transaction = conn.BeginTransaction();

            string sheet = SheetKey(workbookPath), date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            Run(conn, "DELETE FROM prices WHERE snapshot_id IN (SELECT id FROM snapshots WHERE sheet = @s AND day = @d)", ("@s", sheet), ("@d", date));
            Run(conn, "DELETE FROM snapshots WHERE sheet = @s AND day = @d", ("@s", sheet), ("@d", date));

            decimal value = collectionValue ?? cards.Where(c => c.Status != CardStatus.NotOwned).Sum(c => c.Price ?? 0m);
            Run(conn, "INSERT INTO snapshots (sheet, day, currency, gbp, usd, value) VALUES (@s, @d, @c, @g, @u, @v)",
                ("@s", sheet), ("@d", date), ("@c", currency.ToString()), ("@g", rates?["GBP"]), ("@u", rates?["USD"]), ("@v", value));
            long snapshot;
            using (var id = Command(conn, "SELECT last_insert_rowid()"))
                snapshot = (long)id.ExecuteScalar()!;

            foreach (var card in cards)
            {
                if (card.Price is not { } price)
                    continue;
                var described = Describe(card);
                Run(conn, "INSERT INTO cards (key, name, details) VALUES (@k, @n, @d) ON CONFLICT (key) DO UPDATE SET name = @n, details = @d",
                    ("@k", described.Key), ("@n", described.Name), ("@d", described.Details));
                Run(conn, "INSERT OR IGNORE INTO prices SELECT @s, id, @p FROM cards WHERE key = @k",
                    ("@s", snapshot), ("@p", price), ("@k", described.Key));
            }
            transaction.Commit();
        }

        public static bool Refresh(string databasePath, string workbookPath, DateTime day, IReadOnlyList<CardEntry> cards)
        {
            if (!File.Exists(databasePath))
                return false;
            CurrencyMode currency;
            Dictionary<string, decimal>? rates = null;
            using (var conn = Open(databasePath))
            using (var command = Command(conn, "SELECT currency, gbp, usd FROM snapshots WHERE sheet = @s AND day = @d",
                ("@s", SheetKey(workbookPath)), ("@d", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))))
            using (var reader = command.ExecuteReader())
            {
                if (!reader.Read())
                    return false;
                currency = Enum.Parse<CurrencyMode>(reader.GetString(0));
                if (!reader.IsDBNull(1) && !reader.IsDBNull(2))
                    rates = new Dictionary<string, decimal> { ["GBP"] = Number(reader.GetString(1)), ["USD"] = Number(reader.GetString(2)) };
            }
            Record(databasePath, workbookPath, day, currency, rates, cards);
            return true;
        }

        public static HashSet<DateTime> Days(string databasePath, string workbookPath)
        {
            var days = new HashSet<DateTime>();
            if (!File.Exists(databasePath))
                return days;
            using var conn = Open(databasePath);
            using var command = Command(conn, "SELECT day FROM snapshots WHERE sheet = @s", ("@s", SheetKey(workbookPath)));
            using var reader = command.ExecuteReader();
            while (reader.Read())
                days.Add(DateTime.ParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture));
            return days;
        }

        internal static Dictionary<DateTime, HashSet<string>> PastCards(string databasePath, string workbookPath)
        {
            var months = new Dictionary<DateTime, HashSet<string>>();
            if (!File.Exists(databasePath))
                return months;
            using var conn = Open(databasePath);
            using var command = Command(conn, "SELECT month, key FROM past_prices WHERE sheet = @s", ("@s", SheetKey(workbookPath)));
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var month = DateTime.ParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (!months.TryGetValue(month, out var keys))
                    months[month] = keys = new HashSet<string>();
                keys.Add(reader.GetString(1));
            }
            return months;
        }

        internal static void SetPastCards(string databasePath, string workbookPath, DateTime month, IEnumerable<string> keys)
        {
            using var conn = Open(databasePath);
            using var transaction = conn.BeginTransaction();
            string sheet = SheetKey(workbookPath), date = month.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            Run(conn, "DELETE FROM past_prices WHERE sheet = @s AND month = @m", ("@s", sheet), ("@m", date));
            foreach (string key in keys)
                Run(conn, "INSERT OR IGNORE INTO past_prices (sheet, month, key) VALUES (@s, @m, @k)", ("@s", sheet), ("@m", date), ("@k", key));
            transaction.Commit();
        }

        public static PriceHistory Load(string databasePath, string workbookPath, string currencySymbol)
        {
            var history = new PriceHistory();
            if (!File.Exists(databasePath))
                return history;

            using var conn = Open(databasePath);
            string sheet = SheetKey(workbookPath);
            var byId = new Dictionary<long, (Snapshot Snapshot, decimal Factor)>();
            var found = new List<(long Id, DateTime Day, CurrencyMode Currency, decimal? Gbp, decimal? Usd, decimal Value)>();

            using (var command = Command(conn, "SELECT id, day, currency, gbp, usd, value FROM snapshots WHERE sheet = @s ORDER BY day", ("@s", sheet)))
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                    found.Add((reader.GetInt64(0), DateTime.ParseExact(reader.GetString(1), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                        Enum.Parse<CurrencyMode>(reader.GetString(2)), reader.IsDBNull(3) ? null : Number(reader.GetString(3)),
                        reader.IsDBNull(4) ? null : Number(reader.GetString(4)), Number(reader.GetString(5))));
            }
            if (found.Count == 0)
                return history;

            var target = CurrencyHeader.Parse(currencySymbol) ?? found[^1].Currency;
            foreach (var s in found)
            {
                decimal? PerEuro(CurrencyMode c) => c switch { CurrencyMode.GBP => s.Gbp, CurrencyMode.USD => s.Usd, _ => 1m };
                decimal? factor = s.Currency == target ? 1m : PerEuro(target) / PerEuro(s.Currency);
                if (factor is not { } f)
                    continue;
                var snapshot = new Snapshot(s.Day, Math.Round(s.Value * f, 2), new Dictionary<string, decimal>());
                history._snapshots.Add(snapshot);
                byId[s.Id] = (snapshot, f);
            }

            using (var command = Command(conn, """
                SELECT p.snapshot_id, c.key, c.name, c.details, p.price FROM prices p
                JOIN cards c ON c.id = p.card_id JOIN snapshots s ON s.id = p.snapshot_id WHERE s.sheet = @s
                """, ("@s", sheet)))
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    if (!byId.TryGetValue(reader.GetInt64(0), out var entry))
                        continue;
                    string key = reader.GetString(1);
                    if (!history._cards.ContainsKey(key))
                        history._cards[key] = new HistoryCard(key, reader.GetString(2), reader.GetString(3));
                    entry.Snapshot.Prices[key] = Math.Round(Number(reader.GetString(4)) * entry.Factor, 2);
                }
            }
            return history;
        }

        private static decimal Number(string text) => decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

        private IEnumerable<Snapshot> Since(DateTime? from)
        {
            int start = from is { } date ? Math.Max(0, _snapshots.FindLastIndex(s => s.Date <= date)) : 0;
            return _snapshots.Skip(start);
        }

        public IReadOnlyList<HistoryPoint> CollectionValue(DateTime? from) =>
            Since(from).Select(s => new HistoryPoint(s.Date, s.Value)).ToList();

        public IReadOnlyList<HistoryPoint> CardPrices(string key, DateTime? from) =>
            Since(from).Where(s => s.Prices.ContainsKey(key)).Select(s => new HistoryPoint(s.Date, s.Prices[key])).ToList();

        public IReadOnlyList<PriceMove> Moves(DateTime? from)
        {
            if (_snapshots.Count == 0)
                return Array.Empty<PriceMove>();
            var first = new Dictionary<string, decimal>();
            foreach (var snapshot in Since(from))
                foreach (var (key, price) in snapshot.Prices)
                    first.TryAdd(key, price);
            return _snapshots[^1].Prices.Select(p => new PriceMove(_cards[p.Key], first[p.Key], p.Value))
                .Where(m => m.Change != 0).ToList();
        }
    }
}
