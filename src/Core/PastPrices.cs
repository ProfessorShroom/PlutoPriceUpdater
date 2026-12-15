using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// Copyright © Charlie Howard 2025-2026 All rights reserved

namespace PlutoPrice_Updater.Core
{
    public sealed record PastPricesResult(int Filled, int Unavailable);

    public sealed class PastPrices
    {
        private const int Months = 12;
        private const int DaysToTry = 4;
        private const decimal LowestBelievable = 0.05m;

        private sealed record PastCard(CardEntry Card, int ProductId, decimal Multiplier);

        private sealed record Sheet(string Path, CurrencyMode Currency, List<CardEntry> Cards, List<PastCard> Past, HashSet<DateTime> Days,
            Dictionary<DateTime, HashSet<string>> Filled)
        {
            public IEnumerable<string> PastKeys => Past.Select(p => PriceHistory.CardKey(p.Card));

            public bool Needs(DateTime month, DateTime updatesSavedFrom)
            {
                if (Filled.TryGetValue(month, out var keys))
                    return !PastKeys.All(keys.Contains);
                return !Enumerable.Range(0, DaysToTry).Select(n => month.AddDays(n)).Any(d => d >= updatesSavedFrom && Days.Contains(d));
            }
        }

        private readonly AppConfig _config;
        private readonly string _historyPath;
        private byte[]? _buffer;

        public PastPrices(AppConfig config, string? historyPath = null)
        {
            _config = config;
            _historyPath = historyPath ?? PriceHistory.DefaultPath;
        }

        internal Func<HttpClient> CreateHttp { get; init; } = () => new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        internal string? CardDatabasePath { get; init; }
        internal DateTime Today { get; init; } = DateTime.Today;
        internal DateTime UpdatesSavedFrom { get; init; } = new(2026, 12, 15);

        public static List<string> Spreadsheets(AppConfig config, string current) =>
            config.FavouriteFiles.Prepend(current).Concat(config.ExistingRecentFiles())
                .Where(File.Exists).Aggregate(new List<string>(), (found, file) =>
                {
                    if (!found.Any(f => AppConfig.SamePath(f, file)))
                        found.Add(file);
                    return found;
                });

        public async Task<PastPricesResult> FillAsync(IReadOnlyList<string> paths, Action<int, int>? progress, CancellationToken token)
        {
            using var http = CreateHttp();
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", TcgPlayerSource.UserAgent);

            var sheets = ReadSheets(http, paths);
            var thisMonth = new DateTime(Today.Year, Today.Month, 1);
            var months = Enumerable.Range(0, Months + 1).Select(n => thisMonth.AddMonths(-n)).Where(m => m < Today).Take(Months)
                .Where(m => sheets.Any(s => s.Needs(m, UpdatesSavedFrom))).ToList();
            var products = sheets.SelectMany(s => s.Past).Select(p => p.ProductId).ToHashSet();

            int filled = 0;
            for (int i = 0; i < months.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                progress?.Invoke(i + 1, months.Count);
                if (await FillMonthAsync(http, months[i], sheets, products, token))
                    filled++;
            }
            return new PastPricesResult(filled, months.Count - filled);
        }

        private List<Sheet> ReadSheets(HttpClient http, IReadOnlyList<string> paths)
        {
            using var cardDb = CardDatabase.TryOpen(CardDatabasePath);
            var source = new TcgPlayerSource(http, null, 1, 0, cardDb);
            var sheets = new List<Sheet>();
            for (int i = 0; i < paths.Count; i++)
            {
                CollectionData data;
                try
                {
                    data = CollectionReader.Read(paths[i]);
                }
                catch when (i > 0)
                {
                    continue;
                }

                var cards = data.Cards.Select(c => c with { Image = null }).ToList();
                var past = new List<PastCard>();
                foreach (var card in cards.Where(c => !c.PriceOverridden))
                {
                    var game = GameTypeExtensions.ParseGame(card.Game) ?? _config.DefaultGame;
                    var row = new TcgRow(card.Row, game, card.CardmarketId ?? 0, card.SetName, card.SetCode, card.Rarity,
                        card.Name, card.Edition, card.EditionWanted, card.TcgplayerId);
                    if (source.KnownProduct(row) is not { } product)
                        continue;
                    var condition = CardConditions.IsGraded(card.Edition) ? null : CardConditions.Parse(card.Condition);
                    past.Add(new PastCard(card, product, CardConditions.Multiplier(condition, _config.ConditionPercentages)));
                }
                if (past.Count > 0)
                    sheets.Add(new Sheet(paths[i], CurrencyHeader.Parse(data.CurrencySymbol) ?? CurrencyMode.GBP, cards, past,
                        PriceHistory.Days(_historyPath, paths[i]), PriceHistory.PastCards(_historyPath, paths[i])));
            }
            return sheets;
        }

        private async Task<bool> FillMonthAsync(HttpClient http, DateTime month, List<Sheet> sheets, HashSet<int> products, CancellationToken token)
        {
            foreach (var day in Enumerable.Range(0, DaysToTry).Select(n => month.AddDays(n)).Where(d => d < Today))
            {
                string date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (await GetAsync(http, $"https://tcgcsv.com/archive/tcgplayer/prices-{date}.ppmd.7z", token) is not { } archive)
                    continue;
                var quotes = ReadArchive(archive, products, token);
                if (quotes.Count == 0)
                    continue;

                byte[] fx = await GetAsync(http, $"https://api.frankfurter.app/{date}?from=EUR&to=GBP,USD", token)
                    ?? throw new IOException($"There are no exchange rates for {date}.");
                using var json = JsonDocument.Parse(fx);
                var element = json.RootElement.GetProperty("rates");
                var rates = new Dictionary<string, decimal>
                {
                    ["EUR"] = 1m,
                    ["GBP"] = element.GetProperty("GBP").GetDecimal(),
                    ["USD"] = element.GetProperty("USD").GetDecimal()
                };

                foreach (var sheet in sheets.Where(s => s.Needs(month, UpdatesSavedFrom)))
                {
                    Save(sheet, day, quotes, rates);
                    PriceHistory.SetPastCards(_historyPath, sheet.Path, month, sheet.PastKeys);
                }
                return true;
            }
            return false;
        }

        private void Save(Sheet sheet, DateTime day, Dictionary<int, Dictionary<string, TcgQuote>> quotes, Dictionary<string, decimal> rates)
        {
            decimal fromUsd = rates[sheet.Currency.ToString()] / rates["USD"];
            var prices = new Dictionary<int, decimal>();
            foreach (var (card, product, multiplier) in sheet.Past)
            {
                if (quotes.TryGetValue(product, out var subTypes)
                    && TcgPlayerSource.PickSubType(subTypes, card.EditionWanted.Length > 0 ? card.EditionWanted : card.Edition, card.Rarity) is { LowestListing: false } pick
                    && !(subTypes[pick.SubType].Low is { } low && pick.Usd < low * LowestBelievable))
                    prices[card.Row] = Math.Round(pick.Usd * fromUsd * multiplier, 2);
            }
            if (prices.Count == 0)
                return;

            decimal value = sheet.Cards.Where(c => c.Status != CardStatus.NotOwned)
                .Sum(c => prices.TryGetValue(c.Row, out decimal then) ? then : c.Price ?? 0m);
            var cards = sheet.Cards.Where(c => prices.ContainsKey(c.Row)).Select(c => c with { Price = prices[c.Row] }).ToList();
            PriceHistory.Record(_historyPath, sheet.Path, day, sheet.Currency, rates, cards, value);
        }

        private async Task<byte[]?> GetAsync(HttpClient http, string url, CancellationToken token)
        {
            try
            {
                return await RetryPolicy.RunAsync(async () =>
                {
                    if (token.IsCancellationRequested)
                        return null;
                    using var response = await http.GetAsync(url, token);
                    if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
                        return null;
                    response.EnsureSuccessStatusCode();
                    return await response.Content.ReadAsByteArrayAsync(token);
                }, _config.MaxRetries, _config.RetryDelaySeconds);
            }
            finally
            {
                token.ThrowIfCancellationRequested();
            }
        }

        private Dictionary<int, Dictionary<string, TcgQuote>> ReadArchive(byte[] archive, HashSet<int> products, CancellationToken token)
        {
            var quotes = new Dictionary<int, Dictionary<string, TcgQuote>>();
            var reader = new Utf8JsonReader(PpmdArchive.Unpack(archive, ref _buffer), new JsonReaderOptions { AllowMultipleValues = true });
            while (reader.Read())
            {
                token.ThrowIfCancellationRequested();
                using var json = JsonDocument.ParseValue(ref reader);
                if (json.RootElement.TryGetProperty("results", out _))
                    TcgPlayerSource.ReadQuotes(json.RootElement, quotes, products);
            }
            return quotes;
        }
    }
}
