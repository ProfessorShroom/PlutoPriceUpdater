using OfficeOpenXml;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

// Copyright © Charlie Howard 2025-2026 All rights reserved

namespace PlutoPrice_Updater.Core
{
    public class PriceUpdater
    {
        private readonly Action<string>? _log;
        private readonly CurrencyMode _mode;
        private readonly PriceType _priceType;
        private readonly int _maxRetries;
        private readonly double _retryDelaySeconds;
        private readonly int _backupRetentionCount;
        private readonly GameType _defaultGame;
        private readonly bool _embedImages;
        private readonly PriceSource _priceSource;
        private readonly IReadOnlyDictionary<CardCondition, decimal>? _conditionPercentages;

        public PriceUpdater(
            Action<string>? log = null,
            CurrencyMode mode = CurrencyMode.AUTO,
            PriceType priceType = PriceType.avg30,
            int maxRetries = 3,
            double retryDelaySeconds = 2,
            int backupRetentionCount = 5,
            GameType defaultGame = GameTypeExtensions.Default,
            bool embedImages = true,
            PriceSource priceSource = PriceSource.TCGplayer,
            IReadOnlyDictionary<CardCondition, decimal>? conditionPercentages = null)
        {
            _log = log;
            _mode = mode;
            _priceType = priceType;
            _maxRetries = maxRetries;
            _retryDelaySeconds = retryDelaySeconds;
            _backupRetentionCount = backupRetentionCount;
            _defaultGame = defaultGame;
            _embedImages = embedImages;
            _priceSource = priceSource;
            _conditionPercentages = conditionPercentages;
        }

        public PriceUpdater(Action<string>? log, AppConfig config, CurrencyMode? modeOverride = null, PriceType? priceTypeOverride = null, GameType? gameOverride = null, bool? embedImagesOverride = null, PriceSource? priceSourceOverride = null)
            : this(
                log,
                modeOverride ?? config.CurrencyMode,
                priceTypeOverride ?? config.PriceType,
                config.MaxRetries,
                config.RetryDelaySeconds,
                config.BackupRetentionCount,
                gameOverride ?? config.DefaultGame,
                embedImagesOverride ?? config.EmbedImages,
                priceSourceOverride ?? config.PriceSource,
                config.ConditionPercentages)
        {
        }

        private void Log(string msg)
        {
            _log?.Invoke(msg);
        }

        private static readonly Dictionary<GameType, string> PRICE_GUIDE_URLS = new()
        {
            [GameType.MTG] = "https://downloads.s3.cardmarket.com/productCatalog/priceGuide/price_guide_1.json",
            [GameType.YuGiOh] = "https://downloads.s3.cardmarket.com/productCatalog/priceGuide/price_guide_3.json",
            [GameType.Pokemon] = "https://downloads.s3.cardmarket.com/productCatalog/priceGuide/price_guide_6.json"
        };

        private const string FX_API_URL =
            "https://api.frankfurter.app/latest?from=EUR&to=GBP,USD";

        public void Run(string workbookPath, int? onlyRow = null)
        {
            ExcelPackage.License.SetNonCommercialPersonal("Charlie Howard");
            Log($"PlutoPrice Updater {AppVersion.Current}");
            Log($"File: {workbookPath}");
            Log("Starting...");

            WorkbookFile.EnsureNotOpenElsewhere(workbookPath);
            if (onlyRow == null)
                CreateRotatingBackup(workbookPath);

            var work = WorkbookFile.Read(workbookPath, ws => Prepare(ws, onlyRow));
            var cards = WorkbookFile.Edit(workbookPath, (ws, header) =>
            {
                Apply(ws, header, work, onlyRow);
                return CollectionReader.ReadCards(ws, header, images: false);
            });
            SaveHistory(workbookPath, work, cards, onlyRow != null);

            if (work.Missing.Count > 0)
                Log($"{work.Missing.Count} PID(s) not found in price guide: {string.Join(", ", work.Missing.Distinct())}");
            Log($"DONE. Updated {work.UpdatedCount} rows in {work.Currency}{(work.Currency == CurrencyMode.EUR ? " (EUR, no conversion)" : "")}.");
        }

        internal string? HistoryPath { get; init; }
        internal string? CardDatabasePath { get; init; }

        private void SaveHistory(string workbookPath, UpdateWork work, List<CardEntry> cards, bool oneCard)
        {
            try
            {
                string history = HistoryPath ?? PriceHistory.DefaultPath;
                if (oneCard)
                    PriceHistory.Refresh(history, workbookPath, DateTime.Today, cards);
                else
                    PriceHistory.Record(history, workbookPath, DateTime.Today, work.Currency, work.Rates, cards);
            }
            catch (Exception ex)
            {
                Log($"Couldn't save the price history: {ex.Message}");
            }
        }

        private sealed class RowResult
        {
            public required int Row { get; init; }
            public required string Key { get; init; }
            public decimal? Price { get; set; }
            public string Source { get; set; } = "";
            public int? TcgplayerId { get; set; }
            public byte[]? Image { get; set; }
            public int? CorrectTcgplayerId { get; set; }
            public int? CorrectCardmarketId { get; set; }
        }

        private sealed class UpdateWork
        {
            public List<RowResult> Rows { get; } = new();
            public List<string> Missing { get; } = new();
            public CurrencyMode Currency { get; set; }
            public Dictionary<string, decimal>? Rates { get; set; }
            public int UpdatedCount { get; set; }
        }

        private static readonly string[] KeyColumns =
            { "pid", "tcgid", "game", "name", "setname", "setcode", "rarity", "edition", "wanted", "condition" };

        private static string RowKey(ISheet ws, CollectionReader.HeaderInfo header, int row) =>
            string.Join('\u001f', KeyColumns.Select(k => header.Cols.TryGetValue(k, out int c) ? ws.GetText(row, c).Trim() : "")
                .Append(header.Cols.TryGetValue("source", out int s) && CollectionReader.IsCardmarketOnly(ws.GetText(row, s)) ? "cardmarket" : ""));

        private void Apply(ISheet ws, CollectionReader.HeaderInfo header, UpdateWork work, int? onlyRow)
        {
            int Col(string key) => header.Cols.TryGetValue(key, out int c) ? c : -1;
            int priceCol = Col("price"), tsCol = Col("updated"), sourceCol = Col("source"), tcgIdCol = Col("tcgid"),
                imgCol = Col("image"), overrideCol = Col("override");
            if (tsCol == -1)
                throw new InvalidDataException("The spreadsheet's Price Updated column was removed during the update, so nothing was saved.");

            if (onlyRow == null)
            {
                int changes = CurrencyConverter.Convert(ws, header, work.Currency, from =>
                {
                    if (work.Rates == null)
                        throw new IOException("Couldn't get the exchange rates to convert the spreadsheet's amounts, so nothing was saved. Try again later.");
                    decimal PerEuro(CurrencyMode c) => c == CurrencyMode.EUR ? 1m : work.Rates[c.ToString()];
                    return PerEuro(work.Currency) / PerEuro(from);
                });
                if (changes > 0)
                    Log($"Changed the spreadsheet to {work.Currency}: converted its amounts at today's rate and updated its headings and formats.");
            }

            var byRow = work.Rows.ToDictionary(r => r.Row);
            var byKey = work.Rows.GroupBy(r => r.Key).ToDictionary(g => g.Key, g => g.First());
            var found = new HashSet<string>();
            int overridden = 0, idsWritten = 0;

            var rows = Enumerable.Range(header.Row + 1, Math.Max(0, ws.LastRow - header.Row)).ToList();
            if (onlyRow is int only)
            {
                rows = rows.OrderBy(r => r == only ? 0 : 1)
                    .Where(r => byKey.ContainsKey(RowKey(ws, header, r))).Take(1).ToList();
            }

            foreach (int r in rows)
            {
                string key = RowKey(ws, header, r);
                RowResult? result = byRow.TryGetValue(r, out var same) && same.Key == key ? same : byKey.GetValueOrDefault(key);
                if (result != null)
                    found.Add(key);

                if (overrideCol != -1 && CollectionReader.ParseMoney(ws.GetText(r, overrideCol)) is { } manual && manual > 0)
                {
                    ws.SetNumber(r, priceCol, Math.Round(manual, 2));
                    if (sourceCol != -1)
                        ws.SetText(r, sourceCol, CollectionWriter.OverrideSource);
                    overridden++;
                    work.UpdatedCount++;
                }
                else if (result?.Price is { } price)
                {
                    ws.SetNumber(r, priceCol, price);
                    ws.SetText(r, tsCol, DateTime.Now.ToString("yyyy-MM-dd"));
                    if (sourceCol != -1)
                        ws.SetText(r, sourceCol, result.Source);
                    work.UpdatedCount++;
                }

                if (result == null)
                    continue;
                if (result.CorrectCardmarketId is { } rightCardmarket)
                    ws.SetWholeNumber(r, header.Cols["pid"], rightCardmarket);
                if (result.CorrectTcgplayerId is { } rightTcgplayer && tcgIdCol != -1)
                {
                    ws.SetWholeNumber(r, tcgIdCol, rightTcgplayer);
                    if (imgCol != -1 && result.Image != null && ws.HasImage(r, imgCol))
                        ws.RemoveImage(r, imgCol);
                }
                if (tcgIdCol != -1 && result.TcgplayerId is { } tcgId && ws.GetText(r, tcgIdCol).Trim().Length == 0)
                {
                    ws.SetNumber(r, tcgIdCol, tcgId);
                    idsWritten++;
                }
                if (imgCol != -1 && result.Image is { } image && !ws.HasImage(r, imgCol))
                    ws.SetImage(r, imgCol, image);
            }

            if (overridden > 0)
                Log($"{overridden} price(s) taken from the Price Override column.");
            if (idsWritten > 0)
                Log($"Filled in {idsWritten} TCGplayer ID(s).");

            int changed = work.Rows.Count(r => !found.Contains(r.Key));
            if (changed > 0)
                Log($"{changed} card(s) were changed or removed while prices were updating, so they weren't priced. Update again to price them.");

            try
            {
                var (stampRow, stampCol) = SheetStamp.Write(ws, header);
                Log($"Wrote \"{SheetStamp.Text}\" to row {stampRow}, column {stampCol}.");
            }
            catch (Exception ex)
            {
                Log($"Could not write the version to the sheet: {ex.Message}");
            }
        }

        internal Func<HttpClient> CreateHttp { get; init; } = () => new HttpClient();

        private UpdateWork Prepare(ISheet ws, int? onlyRow)
        {
            var work = new UpdateWork();
            using var http = CreateHttp();
            var header = CollectionReader.FindHeader(ws);
            int Col(string key) => header != null && header.Cols.TryGetValue(key, out int c) ? c : -1;
            int row = header?.Row ?? -1;
            int priceCol = Col("price"), tsCol = Col("updated"), pidCol = Col("pid"), gameCol = Col("game"),
                imgCol = Col("image"), setCol = Col("setcode"), setNameCol = Col("setname"), rarityCol = Col("rarity"),
                nameCol = Col("name"), editionCol = Col("edition"), wantedCol = Col("wanted"), conditionCol = Col("condition"),
                tcgIdCol = Col("tcgid"), sourceCol = Col("source"), overrideCol = Col("override");
            string Text(int r, int c) => c == -1 ? string.Empty : ws.GetText(r, c).Trim();

            if (header == null || tsCol == -1)
                throw new InvalidDataException("Could not find required column headers (Card Price, Price Updated, Cardmarket ID) in first 20 rows.");

            Log($"Header found at row: {row}. Cols: Price={priceCol}, TS={tsCol}, PID={pidCol}, Game={(gameCol == -1 ? "none" : gameCol.ToString())}");
            if (gameCol == -1)
                Log($"No Game column found - using {_defaultGame.DisplayName()} for every row.");
            else
                Log($"Game column found - blank or unrecognised cells will use {_defaultGame.DisplayName()}.");

            if (imgCol != -1 && !_embedImages)
                Log("Image column found, but image embedding is turned off.");
            else if (imgCol != -1 && setCol == -1)
                Log("Image column found, but there's no Set Code column to work out each card's image folder from - skipping images.");

            int last = ws.LastRow;

            var rows = new List<(int Row, int Pid, GameType Game, string SetCode)>();
            var tcgRows = new List<TcgRow>();
            var conditions = new Dictionary<int, CardCondition?>();
            var unknownConditions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var unknownGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int r = row + 1; r <= last; r++)
            {
                if (onlyRow is int only && r != only)
                    continue;
                var pidText = ws.GetText(r, pidCol).Trim();
                if (!int.TryParse(pidText, out int pid)
                    && !(pidText.Length == 0 && int.TryParse(Text(r, tcgIdCol), out int onlyTcg) && onlyTcg > 0))
                    continue;

                GameType game = _defaultGame;
                if (gameCol != -1)
                {
                    var gameText = ws.GetText(r, gameCol).Trim();
                    var parsed = GameTypeExtensions.ParseGame(gameText);
                    if (parsed.HasValue)
                    {
                        game = parsed.Value;
                    }
                    else if (gameText.Length > 0 && unknownGames.Add(gameText))
                    {
                        Log($"WARNING: Unrecognised game \"{gameText}\" - using {_defaultGame.DisplayName()} for those rows.");
                    }
                }

                string setCode = Text(r, setCol);
                rows.Add((r, pid, game, setCode));

                string edition = Text(r, editionCol);
                string conditionText = Text(r, conditionCol);
                var condition = CardConditions.Parse(conditionText);
                if (condition == null && conditionText.Length > 0 && unknownConditions.Add(conditionText))
                    Log($"WARNING: Unrecognised condition \"{conditionText}\" - pricing those rows as Near Mint.");
                conditions[r] = CardConditions.IsGraded(edition) ? null : condition;

                int? manualTcgId = int.TryParse(Text(r, tcgIdCol), out int tid) && tid > 0 ? tid : null;
                tcgRows.Add(new TcgRow(r, game, pid, Text(r, setNameCol), setCode, Text(r, rarityCol),
                    Text(r, nameCol), edition, Text(r, wantedCol), manualTcgId));
            }

            if (conditionCol != -1)
                Log("Condition column found - prices are scaled by condition (" +
                    string.Join(", ", Enum.GetValues<CardCondition>().Select(c => $"{c} {CardConditions.Multiplier(c, _conditionPercentages) * 100:0.#}%")) + ").");

            if (rows.Count > 0 && (_priceSource == PriceSource.TCGplayer || (imgCol != -1 && setCol != -1 && _embedImages)))
                CardDatabase.UpdateAsync(http, _log).Wait();
            using var cardDb = CardDatabase.TryOpen(CardDatabasePath);
            if (cardDb == null && rows.Count > 0)
                Log("No card database - matching cards to TCGplayer and finding pictures the slower way.");

            var corrected = CorrectSwappedIds(cardDb, rows, tcgRows);

            var maps = new Dictionary<GameType, Dictionary<int, decimal>>();
            var holoMaps = new Dictionary<GameType, Dictionary<int, decimal>>();
            foreach (var game in rows.Select(x => x.Game).Distinct())
            {
                Log($"Downloading {game.DisplayName()} price guide...");
                using var doc = DownloadPriceGuideAsync(http, game).Result;
                maps[game] = BuildPriceMap(doc);
                holoMaps[game] = BuildPriceMap(doc, "-holo");
            }

            bool IsReverse(string rarity) => rarity.Contains("reverse", StringComparison.OrdinalIgnoreCase);
            bool TryCardmarket(GameType g, int id, string rarity, out decimal eur) =>
                IsReverse(rarity) ? holoMaps[g].TryGetValue(id, out eur) : maps[g].TryGetValue(id, out eur);

            decimal fx = 1m;
            decimal usdPerEur = 1.08m;
            bool convert = true;
            string targetSymbol = "GBP";

            var mode = (onlyRow != null || _mode == CurrencyMode.AUTO) && CurrencyHeader.Parse(header.Currency) is { } sheetCurrency
                ? sheetCurrency : _mode;
            Dictionary<string, decimal> LiveRates() => work.Rates = GetFxRatesAsync(http).Result;
            switch (mode)
            {
                case CurrencyMode.AUTO:
                    try
                    {
                        var rates = LiveRates();
                        fx = rates["GBP"];
                        usdPerEur = rates["USD"];
                        targetSymbol = "GBP";
                        Log($"AUTO FX: 1 EUR = {fx} GBP");
                    }
                    catch
                    {
                        fx = 0.85m;
                        targetSymbol = "GBP";
                        Log("AUTO FX FAILED → fallback GBP 0.85");
                    }
                    break;

                case CurrencyMode.GBP:
                    {
                        var rates = LiveRates();
                        fx = rates["GBP"];
                        usdPerEur = rates["USD"];
                    }
                    targetSymbol = "GBP";
                    Log("Forced GBP mode");
                    break;

                case CurrencyMode.USD:
                    fx = LiveRates()["USD"];
                    usdPerEur = fx;
                    targetSymbol = "USD";
                    Log("Forced USD mode");
                    break;

                case CurrencyMode.EUR:
                default:
                    convert = false;
                    targetSymbol = "EUR";
                    Log("EUR mode selected");
                    try { usdPerEur = LiveRates()["USD"]; }
                    catch { if (_priceSource == PriceSource.TCGplayer) Log($"FX lookup failed - using 1 EUR = {usdPerEur} USD for TCGplayer prices."); }
                    break;
            }

            decimal usdToTarget = targetSymbol == "USD" ? 1m : (convert ? fx : 1m) / usdPerEur;

            var tcgPrices = new Dictionary<int, TcgPrice>();
            var tcgProductIds = new Dictionary<int, int>();
            if (_priceSource == PriceSource.TCGplayer && tcgRows.Count > 0)
            {
                Log("Getting TCGplayer prices (tcgcsv.com)...");
                try
                {
                    var withPrices = tcgRows
                        .Select(t => t with { CardmarketPrice = TryCardmarket(t.Game, t.CardmarketId, t.Rarity, out var eur) ? eur : null })
                        .ToList();
                    tcgPrices = new TcgPlayerSource(http, _log, _maxRetries, _retryDelaySeconds, cardDb)
                        .GetPricesAsync(withPrices, tcgProductIds).Result;
                }
                catch (Exception ex)
                {
                    Log($"TCGplayer prices failed ({ex.GetBaseException().Message}) - using Cardmarket for every card.");
                }
            }

            work.Currency = Enum.Parse<CurrencyMode>(targetSymbol);
            int fromTcg = 0, fromListings = 0, fromCardmarket = 0, chosenCardmarket = 0;

            bool HasOverride(int r) => CollectionReader.ParseMoney(Text(r, overrideCol)) is { } manual && manual > 0;

            foreach (var (r, pid, game, _) in rows)
            {
                decimal value;
                string source;

                var result = new RowResult
                {
                    Row = r,
                    Key = RowKey(ws, header, r),
                    TcgplayerId = tcgProductIds.TryGetValue(r, out int product) ? product : null,
                    CorrectTcgplayerId = corrected.TryGetValue(r, out var fix) ? fix.Tcgplayer : null,
                    CorrectCardmarketId = fix.Cardmarket
                };
                work.Rows.Add(result);
                int counted = HasOverride(r) ? 0 : 1;
                bool onlyCardmarket = CollectionReader.IsCardmarketOnly(Text(r, sourceCol));

                if (!onlyCardmarket && tcgPrices.TryGetValue(r, out var tcg))
                {
                    value = tcg.Usd * usdToTarget;
                    source = tcg.LowestListing ? $"TCGPlayer ({tcg.SubType}, lowest listing)" : $"TCGPlayer ({tcg.SubType})";
                    fromTcg += counted;
                    if (tcg.LowestListing)
                        fromListings += counted;
                }
                else if (TryCardmarket(game, pid, Text(r, rarityCol), out var eur) && (!onlyCardmarket || eur > 0))
                {
                    value = convert ? eur * fx : eur;
                    source = onlyCardmarket ? CollectionReader.CardmarketOnlyText : "Cardmarket";
                    if (onlyCardmarket)
                        chosenCardmarket += counted;
                    else
                        fromCardmarket += counted;
                }
                else
                {
                    if (counted > 0)
                        work.Missing.Add(pid > 0 ? $"{pid} ({game.DisplayName()})" : $"TCGplayer {Text(r, tcgIdCol)} ({game.DisplayName()})");
                    continue;
                }

                result.Price = Math.Round(value * CardConditions.Multiplier(conditions.GetValueOrDefault(r), _conditionPercentages), 2);
                result.Source = source;
            }

            if (_priceSource == PriceSource.TCGplayer)
            {
                Log($"Prices: {fromTcg} from TCGplayer" +
                    (fromListings > 0 ? $" ({fromListings} with no recent sales, priced at the lowest listing)" : "") +
                    $", {fromCardmarket} from Cardmarket (not on TCGplayer, or no sales or listings there)" +
                    (chosenCardmarket > 0 ? $", {chosenCardmarket} from Cardmarket because you chose it for the card." : "."));
                if (tcgIdCol == -1)
                    Log("Tip: add a \"TCGplayer ID\" column to see (and correct) which TCGplayer product each card was matched to.");
            }

            if (imgCol != -1 && setCol != -1 && _embedImages)
            {
                var images = new CardImageProvider(http, _log);
                var results = work.Rows.ToDictionary(x => x.Row);
                int added = 0, alreadyThere = 0, fromTcgImages = 0;

                foreach (var (r, pid, game, setCode) in rows)
                {
                    int? rightTcgplayer = results[r].CorrectTcgplayerId;
                    if (ws.HasImage(r, imgCol) && rightTcgplayer == null)
                    {
                        alreadyThere++;
                        continue;
                    }

                    try
                    {
                        int? tcgId = rightTcgplayer ?? (tcgProductIds.TryGetValue(r, out int matched) ? matched
                            : int.TryParse(Text(r, tcgIdCol), out int typed) && typed > 0 ? typed : null);

                        int? expansion = pid > 0 ? cardDb?.FindCardmarket(game, pid)?.ExpansionId : null;
                        var data = images.GetAsync(game, pid, setCode, tcgId, expansion).Result;
                        if (data == null)
                            continue;

                        results[r].Image = data;
                        added++;
                        if (tcgId != null && images.LastFromTcgPlayer)
                            fromTcgImages++;
                    }
                    catch (Exception ex)
                    {
                        Log($"Could not add image for {pid}: {ex.Message}");
                    }
                }

                Log($"Images: {added} added ({fromTcgImages} from TCGplayer, {added - fromTcgImages} from Cardmarket), {alreadyThere} already in the sheet.");
            }

            return work;
        }

        private Dictionary<int, (int? Tcgplayer, int? Cardmarket)> CorrectSwappedIds(CardDatabase? db,
            List<(int Row, int Pid, GameType Game, string SetCode)> rows, List<TcgRow> tcgRows)
        {
            var corrected = new Dictionary<int, (int? Tcgplayer, int? Cardmarket)>();
            if (db == null)
                return corrected;

            for (int i = 0; i < tcgRows.Count; i++)
            {
                var row = tcgRows[i];
                if (row.CardmarketId <= 0 || row.ManualProductId is not { } typed
                    || db.CheckedLink(row.Game, cardmarketId: row.CardmarketId) is not { } right || right.TcgplayerId == typed
                    || db.CheckedLink(row.Game, tcgplayerId: typed) is not { } other)
                    continue;

                string card = $"Row {row.Row} ({string.Join(' ', new[] { row.CardName, row.SetCode }.Where(t => t.Length > 0))})";
                if (TcgPlayerSource.SameRarity(row.Rarity, other.Rarity) && !TcgPlayerSource.SameRarity(row.Rarity, right.Rarity))
                {
                    corrected[row.Row] = (null, other.CardmarketId);
                    tcgRows[i] = row with { CardmarketId = other.CardmarketId };
                    rows[i] = rows[i] with { Pid = other.CardmarketId };
                    Log($"{card}: the two IDs were for different versions. Changed the Cardmarket ID from {row.CardmarketId} to {other.CardmarketId}, the {other.Rarity}.");
                }
                else
                {
                    corrected[row.Row] = (right.TcgplayerId, null);
                    tcgRows[i] = row with { ManualProductId = right.TcgplayerId };
                    Log($"{card}: the two IDs were for different versions. Changed the TCGplayer ID from {typed} to {right.TcgplayerId}, the {right.Rarity}, so its price may change. Check that's the version you have.");
                }
            }
            return corrected;
        }

        private void CreateRotatingBackup(string workbookPath) =>
            Backups.Create(workbookPath, _backupRetentionCount, Log);

        private async Task<JsonDocument> DownloadPriceGuideAsync(HttpClient http, GameType game)
        {
            string url = PRICE_GUIDE_URLS[game];
            var json = await RetryPolicy.RunAsync(
                () => http.GetStringAsync(url),
                _maxRetries, _retryDelaySeconds, _log, $"GET {Path.GetFileName(url)}");
            return JsonDocument.Parse(json);
        }

        private Dictionary<int, decimal> BuildPriceMap(JsonDocument doc, string suffix = "")
        {
            var map = new Dictionary<int, decimal>();

            string fieldName = _priceType switch
            {
                PriceType.trend => "trend",
                PriceType.avg7 => "avg7",
                PriceType.avg30 => "avg30",
                _ => "avg30"
            };

            if (suffix.Length == 0)
                Log($"Using price field: {fieldName}");
            fieldName += suffix;

            if (!doc.RootElement.TryGetProperty("priceGuides", out var guides))
                return map;

            foreach (var e in guides.EnumerateArray())
            {
                if (!e.TryGetProperty("idProduct", out var idEl))
                    continue;

                if (!e.TryGetProperty(fieldName, out var priceEl))
                    continue;

                if (!int.TryParse(idEl.ToString(), out int id))
                    continue;

                if (!decimal.TryParse(
                        priceEl.ToString(),
                        NumberStyles.Any,
                        CultureInfo.InvariantCulture,
                        out var price))
                    continue;

                map[id] = price;
            }

            return map;
        }

        private async Task<Dictionary<string, decimal>> GetFxRatesAsync(HttpClient http)
        {
            return await RetryPolicy.RunAsync(async () =>
            {
                var txt = await http.GetStringAsync(FX_API_URL);
                using var j = JsonDocument.Parse(txt);
                var ratesEl = j.RootElement.GetProperty("rates");
                return new Dictionary<string, decimal>
                {
                    ["GBP"] = ratesEl.GetProperty("GBP").GetDecimal(),
                    ["USD"] = ratesEl.GetProperty("USD").GetDecimal()
                };
            }, _maxRetries, _retryDelaySeconds, _log, "FX rate lookup");
        }
    }
}
