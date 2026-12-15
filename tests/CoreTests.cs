using System.Net;
using OfficeOpenXml;
using PlutoPrice_Updater.Core;
using Xunit;

// Copyright © Charlie Howard 2025-2026 All rights reserved

namespace PlutoPrice_Updater.Tests
{
    public class MoneyTests
    {
        [Theory]
        [InlineData("49.99", 49.99)]
        [InlineData("£1,234.50", 1234.50)]
        [InlineData("1.234,50 €", 1234.50)]
        [InlineData("12,5", 12.5)]
        [InlineData("1,234", 1234)]
        [InlineData("-5", -5)]
        [InlineData("(5.00)", -5)]
        public void Parses(string text, double expected) => Assert.Equal((decimal)expected, CollectionReader.ParseMoney(text));

        [Theory]
        [InlineData("")]
        [InlineData("Pulled")]
        [InlineData("£")]
        public void NotMoney(string text) => Assert.Null(CollectionReader.ParseMoney(text));
    }

    public class CurrencyHeaderTests
    {
        [Theory]
        [InlineData("Card Price (£)", CurrencyMode.USD, "Card Price ($)")]
        [InlineData("Card Price ($)", CurrencyMode.EUR, "Card Price (€)")]
        [InlineData("Card Price (USD)", CurrencyMode.GBP, "Card Price (GBP)")]
        [InlineData("Card Price (£)", CurrencyMode.GBP, null)]
        [InlineData("Card Price", CurrencyMode.USD, null)]
        [InlineData("Card Price (each)", CurrencyMode.USD, null)]
        public void Relabels(string header, CurrencyMode target, string? expected) =>
            Assert.Equal(expected, CurrencyHeader.Relabel(header, target));
    }

    public class CurrencyFormatTests
    {
        [Theory]
        [InlineData("£#,##0.00", "$#,##0.00")]
        [InlineData("\"£\"#,##0.00;-\"£\"#,##0.00", "\"$\"#,##0.00;-\"$\"#,##0.00")]
        [InlineData("[$£-809]#,##0.00", "\"$\"#,##0.00")]
        [InlineData("[$-809]dd mmmm yyyy", "[$-809]dd mmmm yyyy")]
        [InlineData("0.00%", "0.00%")]
        public void ToDollars(string format, string expected) =>
            Assert.Equal(expected, CurrencyHeader.ChangeFormat(format, CurrencyMode.USD));
    }

    public class ShopLinkTests
    {
        private static CardEntry Card(string name, string code, string game, int? cardmarket, int? tcgplayer) =>
            new(2, name, "Metal Raiders", code, "", game, "", "✖", "", null, "", null, cardmarket, CardStatus.NotOwned, null, TcgplayerId: tcgplayer);

        [Theory]
        [InlineData(Shop.TCGplayer, 5, 7, "£", "https://www.tcgplayer.com/product/7")]
        [InlineData(Shop.TCGplayer, 5, null, "£", "https://www.tcgplayer.com/search/yugioh/product?view=grid&q=A%20%26%20B%20Metal%20Raiders")]
        [InlineData(Shop.Cardmarket, 5, 7, "£", "https://www.cardmarket.com/en/YuGiOh/Products?idProduct=5")]
        [InlineData(Shop.Cardmarket, null, 7, "£", "https://www.cardmarket.com/en/YuGiOh/Products/Search?searchString=A%20%26%20B")]
        [InlineData(Shop.eBay, 5, 7, "£", "https://www.ebay.co.uk/sch/i.html?_nkw=A%20%26%20B%20MRD-018")]
        [InlineData(Shop.eBay, 5, 7, "$", "https://www.ebay.com/sch/i.html?_nkw=A%20%26%20B%20MRD-018")]
        public void Links(Shop shop, int? cardmarket, int? tcgplayer, string currency, string expected) =>
            Assert.Equal(expected, ShopLinks.For(shop, Card("A & B", "MRD-018", "", cardmarket, tcgplayer), GameType.YuGiOh, currency));

        [Fact]
        public void UsesTheCardsGame() =>
            Assert.Contains("/Pokemon/", ShopLinks.For(Shop.Cardmarket, Card("Eevee", "", "Pokémon", 5, null), GameType.YuGiOh, "£"));

        [Theory]
        [InlineData("Charizard", "BS 4", "Pokémon", "Pokemon%20Charizard%20Metal%20Raiders%204%20-championship%20-championships%20-jumbo%20-celebration%20-celebrations%20-25th%20-30th")]
        [InlineData("", "BS 4", "Pokémon", "Pokemon%20Metal%20Raiders%204%20-championship%20-championships%20-jumbo%20-celebration%20-celebrations%20-25th%20-30th")]
        [InlineData("Eevee δ", "DS 69", "Pokémon", "Pokemon%20Eevee%20Metal%20Raiders%2069%20-championship%20-championships%20-jumbo%20-celebration%20-celebrations%20-25th%20-30th")]
        [InlineData("Shock", "LEA 174", "MTG", "MTG%20Shock%20Metal%20Raiders")]
        [InlineData("", "LOB-001", "Yu-Gi-Oh!", "LOB-001")]
        [InlineData("Kuriboh", "", "Yu-Gi-Oh!", "Yugioh%20Kuriboh%20Metal%20Raiders")]
        public void EbaySearchesNameTheGame(string name, string code, string game, string query) =>
            Assert.Equal("https://www.ebay.co.uk/sch/i.html?_nkw=" + query, ShopLinks.For(Shop.eBay, Card(name, code, game, null, null), GameType.YuGiOh, "£"));

        [Theory]
        [InlineData("Base Set", "Common", "1st Edition", "Pokemon Eevee Base Set 4 1st Edition -championship -championships -jumbo -celebration -celebrations -25th -30th")]
        [InlineData("Base Set", "Common", "Unlimited", "Pokemon Eevee Base Set 4 -championship -championships -jumbo -celebration -celebrations -25th -30th")]
        [InlineData("Base Set", "Common (Reverse Holo)", "", "Pokemon Eevee Base Set 4 Reverse -championship -championships -jumbo -celebration -celebrations -25th -30th")]
        [InlineData("30th Celebration", "Common", "", "Pokemon Eevee 30th Celebration 4 30th Celebration -championship -championships -jumbo")]
        public void EbaySearchesPickTheVersion(string set, string rarity, string wanted, string query) =>
            Assert.EndsWith("=" + query, Uri.UnescapeDataString(ShopLinks.For(Shop.eBay,
                Card("Eevee", "BS 4", "Pokémon", null, null) with { SetName = set, Rarity = rarity, EditionWanted = wanted }, GameType.YuGiOh, "£")));

        [Theory]
        [InlineData("1st Edition", "A LOB-001 1st Edition")]
        [InlineData("LIMITED EDITION", "A LOB-001")]
        [InlineData("Unlimited", "A LOB-001")]
        public void EbayOnlyNamesFirstEditions(string wanted, string query) =>
            Assert.EndsWith("=" + query, Uri.UnescapeDataString(ShopLinks.For(Shop.eBay,
                Card("A", "LOB-001", "", null, null) with { EditionWanted = wanted }, GameType.YuGiOh, "£")));

        [Theory]
        [InlineData("004/102", "1999-01-09", "4/102")]
        [InlineData("040/165", "2002-09-15", "40/165")]
        [InlineData("054/078", "2022-07-01", "054/078")]
        [InlineData("215/197", "2023-08-11", "215/197")]
        [InlineData("SM176", "2019-01-01", "SM176")]
        [InlineData("RC14/RC25", "2013-11-06", "RC14/RC25")]
        [InlineData("", "2013-11-06", null)]
        [InlineData("55", "2013-11-06", null)]
        public void PokemonNumbersAreAsPrinted(string number, string released, string? expected) =>
            Assert.Equal(expected, ShopLinks.PrintedNumber(number, DateTime.Parse(released, System.Globalization.CultureInfo.InvariantCulture)));
    }

    public sealed class CardDatabaseTests : IDisposable
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("plutoprice-tests-").FullName;
        private string DbPath => Path.Combine(_dir, "cards.db");

        public void Dispose() => Directory.Delete(_dir, true);

        public CardDatabaseTests()
        {
            using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={DbPath};Pooling=False");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = CardDatabase.Schema + $"""
                INSERT INTO meta VALUES ('schema_version', '{CardDatabase.SchemaVersion}'), ('built_at', '2099-01-01T00:00:00Z');
                INSERT INTO tcg_products (product_id, game, group_id, set_name, name, number, rarity, release_date) VALUES
                    (11, 'YuGiOh', 1, 'Magnificent Mavens', 'Card', 'MAMA-EN107', 'Ultra Pharaoh’s Rare', '2022-11-04'),
                    (12, 'YuGiOh', 1, 'Magnificent Mavens', 'Card', 'MAMA-EN107', 'Secret Pharaoh’s Rare', '2022-11-04'),
                    (13, 'YuGiOh', 2, 'Legend (Worldwide English)', 'Card', 'LOB-EN001', 'Ultra Rare', '2002-03-08'),
                    (14, 'YuGiOh', 3, 'Legend (25th Anniversary Edition)', 'Card', 'LOB-EN001', 'Ultra Rare', '2023-04-20'),
                    (21, 'Pokemon', 4, 'Base Set', 'Charizard', '004/102', 'Holo Rare', '1999-01-09'),
                    (22, 'Pokemon', 5, 'Base Set (Shadowless)', 'Charizard', '004/102', 'Holo Rare', '1999-01-09'),
                    (23, 'Pokemon', 6, 'Prismatic Evolutions', 'Eevee (Master Ball Pattern)', '074/131', 'Common', '2025-01-17'),
                    (24, 'Pokemon', 7, 'World Championship Decks', 'Eevee - 2007 (Tom Roos)', '69/113', 'Common', '2007-01-01'),
                    (25, 'Pokemon', 8, 'Jumbo Cards', 'Charizard', '004/102', 'Promo', '2015-04-01');
                INSERT INTO cm_products (product_id, game, name, expansion_id, metacard_id) VALUES
                    (1, 'YuGiOh', 'Card', 1, 1), (2, 'YuGiOh', 'Card', 1, 1);
                INSERT INTO links VALUES (1, 11, 'YuGiOh', '', 'Exact', 'verified'), (2, 12, 'YuGiOh', '', 'Exact', 'verified');
                """;
            cmd.ExecuteNonQuery();
        }

        [Theory]
        [InlineData("YuGiOh", "MAMA-EN107", "", 11, "", "Card MAMA-EN107 Ultra Pharaoh's")]
        [InlineData("YuGiOh", "MAMA-EN107", "", 12, "1st Edition", "Card MAMA-EN107 Secret Pharaoh's 1st Edition")]
        [InlineData("YuGiOh", "LOB-EN001", "", 13, "", "Card LOB-EN001 -25th")]
        [InlineData("YuGiOh", "LOB-EN001", "", 14, "", "Card LOB-EN001 25th")]
        [InlineData("Pokemon", "BS 4", "", 21, "Unlimited", "Pokemon Card 4/102 -shadowless EX")]
        [InlineData("Pokemon", "BS 4", "", 22, "", "Pokemon Card 4/102 Shadowless EX")]
        [InlineData("Pokemon", "BS 4", "", 22, "1st Edition", "Pokemon Card 4/102 1st Edition EX")]
        [InlineData("Pokemon", "PRE 74", "", 23, "", "Pokemon Card 074/131 Master Ball EX")]
        [InlineData("Pokemon", "PRE 74", "Common (Poké Ball Pattern)", null, "", "Pokemon Card Set 74 Poke Ball EX")]
        [InlineData("Pokemon", "W07 69", "", 24, "", "Pokemon Card 69/113 World Championship -jumbo -celebration -celebrations -25th -30th")]
        [InlineData("Pokemon", "JUM 4", "", 25, "", "Pokemon Card 4/102 Jumbo -championship -championships -celebration -celebrations -25th -30th")]
        public void EbaySearchesTellVersionsApart(string game, string code, string rarity, int? tcgplayer, string wanted, string query)
        {
            using var db = CardDatabase.TryOpen(DbPath);
            var card = new CardEntry(2, "Card", "Set", code, rarity, game, "", "✖", "", null, "", null, null, CardStatus.NotOwned, null,
                EditionWanted: wanted, TcgplayerId: tcgplayer);
            Assert.EndsWith("?_nkw=" + System.Text.RegularExpressions.Regex.Replace(query, "EX$", "-championship -championships -jumbo -celebration -celebrations -25th -30th"),
                Uri.UnescapeDataString(ShopLinks.For(Shop.eBay, card, GameType.YuGiOh, "£", db)));
        }

        [Theory]
        [InlineData("Ultra Parallel Rare (V.1)", 1, 12, 1, 11)]
        [InlineData("Secret Pharaoh's Rare", 1, 12, 2, 12)]
        [InlineData("Ultra Pharaoh's Rare", 1, 11, 1, 11)]
        [InlineData("Ultra Rare", 1, 13, 1, 13)]
        public void UpdatesCorrectSwappedIds(string rarity, int cardmarket, int tcgplayer, int expectedCardmarket, int expectedTcgplayer)
        {
            string path = Path.Combine(_dir, "sheet.ods");
            CollectionWriter.CreateCollection(path);
            CollectionWriter.AddCard(path, new CardPrinting(GameType.YuGiOh, cardmarket, tcgplayer, "Card", "Set", "MAMA-EN107", rarity, "", null, null), 0);
            new PriceUpdater(null, CurrencyMode.GBP, maxRetries: 1, embedImages: false, priceSource: PriceSource.Cardmarket)
            {
                CreateHttp = () => new HttpClient(new UpdateTests.FakeSite()),
                CardDatabasePath = DbPath
            }.Run(path);
            var card = Assert.Single(CollectionReader.Read(path).Cards);
            Assert.Equal((expectedCardmarket, expectedTcgplayer), (card.CardmarketId, card.TcgplayerId));
            Assert.Equal(expectedCardmarket * 5m, card.Price);
        }
    }

    public class VersionTests
    {
        [Theory]
        [InlineData("5.5.1.0", "5.5.0.1", 1)]
        [InlineData("5.5.0.0", "5.5.0.0b2", 1)]
        [InlineData("5.5.0.0b10", "5.5.0.0b9", 1)]
        [InlineData("5.5.0.0", "5.5.0.0", 0)]
        public void Compares(string a, string b, int expected)
        {
            Assert.True(UpdateChecker.TryParse(a, out var va, out var ba));
            Assert.True(UpdateChecker.TryParse(b, out var vb, out var bb));
            Assert.Equal(expected, Math.Sign(UpdateChecker.Compare(va, ba, vb, bb)));
        }
    }

    public sealed class UpdateTests : IDisposable
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("plutoprice-tests-").FullName;

        public void Dispose() => Directory.Delete(_dir, true);

        internal sealed class FakeSite : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                string body = request.RequestUri!.Host.Contains("frankfurter")
                    ? """{"rates":{"GBP":0.5,"USD":2}}"""
                    : """{"priceGuides":[{"idProduct":1,"avg30":10},{"idProduct":2,"avg30":20},{"idProduct":3,"avg30":30}]}""";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
            }
        }

        private static CardPrinting Printing(int id) =>
            new(GameType.YuGiOh, id, null, $"Card {id}", "Set", $"SET-00{id}", "Common", "", null, null);

        private string NewSheet(string extension, int cards = 3)
        {
            string path = Path.Combine(_dir, "sheet" + extension);
            if (extension == ".ods")
            {
                CollectionWriter.CreateCollection(path);
            }
            else
            {
                ExcelPackage.License.SetNonCommercialPersonal("Charlie Howard");
                using var pkg = new ExcelPackage();
                var ws = pkg.Workbook.Worksheets.Add("Cards");
                string[] headers = { "Card Name", "Set Code", "Card Price (£)", "Price Override (£)", "Price Updated", "Cardmarket ID", "Edition Owned", "Bought For (£)", "Price Source" };
                for (int c = 0; c < headers.Length; c++)
                    ws.Cells[1, c + 1].Value = headers[c];
                pkg.SaveAs(new FileInfo(path));
            }
            for (int id = 1; id <= cards; id++)
                CollectionWriter.AddCard(path, Printing(id), 0);
            return path;
        }

        private static void Update(string path, CurrencyMode mode = CurrencyMode.GBP, int? row = null, Action? midway = null, List<string>? log = null)
        {
            void Log(string line)
            {
                log?.Add(line);
                if (midway != null && line.StartsWith("Downloading"))
                {
                    var action = midway;
                    midway = null;
                    action();
                }
            }
            new PriceUpdater(Log, mode, maxRetries: 1, embedImages: false, priceSource: PriceSource.Cardmarket)
            {
                CreateHttp = () => new HttpClient(new FakeSite()),
                CardDatabasePath = Path.Combine(Path.GetDirectoryName(path)!, "cards.db")
            }.Run(path, row);
        }

        private static CardEntry Card(string path, int id) => CollectionReader.Read(path).Cards.Single(c => c.CardmarketId == id);

        [Theory]
        [InlineData(".ods")]
        [InlineData(".xlsx")]
        public void PricesEveryCard(string extension)
        {
            string path = NewSheet(extension);
            Update(path);
            Assert.Equal(new decimal?[] { 5, 10, 15 }, CollectionReader.Read(path).Cards.Select(c => c.Price));
            Assert.All(CollectionReader.Read(path).Cards, c => Assert.Equal(DateTime.Now.ToString("yyyy-MM-dd"), c.PriceUpdated));
        }

        [Theory]
        [InlineData(".ods")]
        [InlineData(".xlsx")]
        public void KeepsEditsSavedDuringTheUpdate(string extension)
        {
            string path = NewSheet(extension);
            Update(path, midway: () => CollectionWriter.Update(path, Card(path, 2), "✖", 123.45m, false, null, 0));
            Assert.Equal(123.45m, Card(path, 2).BoughtFor);
            Assert.Equal(10m, Card(path, 2).Price);
        }

        [Theory]
        [InlineData(".ods")]
        [InlineData(".xlsx")]
        public void FollowsCardsThatMoveDuringTheUpdate(string extension)
        {
            string path = NewSheet(extension);
            var log = new List<string>();
            Update(path, midway: () => CollectionWriter.RemoveCard(path, Card(path, 1), 0), log: log);
            var cards = CollectionReader.Read(path).Cards;
            Assert.Equal(new int?[] { 2, 3 }, cards.Select(c => c.CardmarketId));
            Assert.Equal(new decimal?[] { 10, 15 }, cards.Select(c => c.Price));
            Assert.Contains(log, l => l.StartsWith("1 card(s) were changed or removed"));
        }

        [Fact]
        public void KeepsCardsAddedDuringTheUpdate()
        {
            string path = NewSheet(".ods", 2);
            Update(path, midway: () => CollectionWriter.AddCard(path, Printing(3), 0));
            Assert.Equal(3, CollectionReader.Read(path).Cards.Count);
            Assert.Null(Card(path, 3).Price);
            Assert.Equal(10m, Card(path, 2).Price);
        }

        [Theory]
        [InlineData(".~lock.sheet.ods#", false)]
        [InlineData("~$sheet.ods", false)]
        [InlineData(".~lock.sheet.ods#", true)]
        public void RefusesWhileOpenElsewhere(string lockName, bool openedMidway)
        {
            string path = NewSheet(".ods");
            byte[] before = File.ReadAllBytes(path);
            void Open() => File.WriteAllText(Path.Combine(_dir, lockName), "");
            if (!openedMidway)
                Open();
            Assert.Throws<IOException>(() => Update(path, midway: openedMidway ? Open : null));
            Assert.Equal(before, File.ReadAllBytes(path));
        }

        [Theory]
        [InlineData(".ods")]
        [InlineData(".xlsx")]
        public void CurrencyHeadingFollowsThePrices(string extension)
        {
            string path = NewSheet(extension);
            Update(path, CurrencyMode.USD);
            Assert.Equal("$", CollectionReader.Read(path).CurrencySymbol);
            Assert.Equal(20m, Card(path, 1).Price);
            Update(path, CurrencyMode.EUR);
            Assert.Equal("€", CollectionReader.Read(path).CurrencySymbol);
            Assert.Equal(10m, Card(path, 1).Price);
        }

        [Fact]
        public void OneCardUsesTheSheetsCurrency()
        {
            string path = NewSheet(".ods");
            Update(path, CurrencyMode.USD, row: Card(path, 2).Row);
            Assert.Equal("£", CollectionReader.Read(path).CurrencySymbol);
            Assert.Equal(10m, Card(path, 2).Price);
            Assert.Null(Card(path, 1).Price);
        }

        [Theory]
        [InlineData(".ods")]
        [InlineData(".xlsx")]
        public void OverrideCanBeSetAndRemoved(string extension)
        {
            string path = NewSheet(extension);
            Update(path);
            var saved = CollectionWriter.Update(path, Card(path, 1), "✔", 50m, false, 99.5m, 0);
            Assert.Equal((99.5m, 99.5m), (saved.Price, saved.PriceOverride));
            Assert.Equal((99.5m, 99.5m), (Card(path, 1).Price, Card(path, 1).PriceOverride));
            Update(path);
            Assert.Equal(99.5m, Card(path, 1).Price);

            CollectionWriter.Update(path, Card(path, 1), "✔", 50m, false, null, 0);
            Assert.False(Card(path, 1).PriceOverridden);
            Update(path, row: Card(path, 1).Row);
            Assert.Equal(5m, Card(path, 1).Price);
            Assert.Equal(50m, Card(path, 1).BoughtFor);
            Assert.Equal(10m, Card(path, 2).Price);
        }

        [Theory]
        [InlineData(".ods")]
        [InlineData(".xlsx")]
        public void CardmarketCanBeChosenForOneCard(string extension)
        {
            string path = NewSheet(extension);
            Update(path);
            Assert.False(Card(path, 1).CardmarketOnly);
            Assert.True(CollectionWriter.Update(path, Card(path, 1), "✔", null, false, null, 0, cardmarketOnly: true).CardmarketOnly);
            Update(path);
            Assert.True(Card(path, 1).CardmarketOnly);
            Assert.False(Card(path, 2).CardmarketOnly);
            Assert.Equal(5m, Card(path, 1).Price);

            Update(path, midway: () => CollectionWriter.Update(path, Card(path, 2), "✔", null, false, null, 0, cardmarketOnly: true));
            Assert.True(Card(path, 2).CardmarketOnly);

            CollectionWriter.Update(path, Card(path, 1), "✔", null, false, 99m, 0, cardmarketOnly: true);
            Assert.False(Card(path, 1).CardmarketOnly);
            CollectionWriter.Update(path, Card(path, 2), "✔", null, false, null, 0, cardmarketOnly: false);
            Update(path);
            Assert.False(Card(path, 2).CardmarketOnly);
        }

        [Fact]
        public void OneCardUpdatesTodaysHistory()
        {
            string path = NewSheet(".ods");
            CollectionWriter.Update(path, Card(path, 1), "✔", null, false, 99m, 0);
            Update(path, row: Card(path, 1).Row);
            Assert.Empty(PriceHistory.Load(path, "£").CollectionValue(null));
            Update(path);
            Assert.Equal(99m, Assert.Single(PriceHistory.Load(path, "£").CollectionValue(null)).Value);
            CollectionWriter.Update(path, Card(path, 1), "✔", null, false, null, 0);
            Update(path, row: Card(path, 1).Row);
            var history = PriceHistory.Load(path, "£");
            Assert.Equal(5m, Assert.Single(history.CollectionValue(null)).Value);
            Assert.Equal(3, history.Cards.Count);
        }

        [Fact]
        public void OverrideWins()
        {
            string path = NewSheet(".xlsx");
            using (var pkg = new ExcelPackage(new FileInfo(path)))
            {
                pkg.Workbook.Worksheets[0].Cells[2, 4].Value = 99.5;
                pkg.Save();
            }
            Update(path);
            Assert.Equal(99.5m, Card(path, 1).Price);
            Assert.Equal(10m, Card(path, 2).Price);
        }

        [Theory]
        [InlineData(".ods")]
        [InlineData(".xlsx")]
        public void ChangingCurrencyConvertsWhatWasPaid(string extension)
        {
            string path = NewSheet(extension);
            CollectionWriter.Update(path, Card(path, 1), "✔", 50m, false, null, 0);
            CollectionWriter.Update(path, Card(path, 2), "✔", null, true, null, 0);
            Update(path, CurrencyMode.USD);
            Assert.Equal(200m, Card(path, 1).BoughtFor);
            Assert.True(Card(path, 2).Pulled);
            Update(path, CurrencyMode.USD);
            Assert.Equal(200m, Card(path, 1).BoughtFor);
            Update(path, CurrencyMode.GBP);
            Assert.Equal(50m, Card(path, 1).BoughtFor);
        }

        [Fact]
        public void KeepsPriceHistory()
        {
            string path = NewSheet(".ods");
            CollectionWriter.Update(path, Card(path, 1), "✔", null, false, null, 0);
            Update(path);
            Update(path);
            var today = Assert.Single(PriceHistory.Load(path, "£").CollectionValue(null));
            Assert.Equal(new HistoryPoint(DateTime.Today, 5m), today);

            var rates = new Dictionary<string, decimal> { ["GBP"] = 0.5m, ["USD"] = 1m };
            var before = CollectionReader.Read(path).Cards.Select(c => c with { Price = c.Price + (c.CardmarketId == 2 ? 2 : -1) }).ToList();
            PriceHistory.Record(path, DateTime.Today.AddDays(-40), CurrencyMode.GBP, rates, before);
            PriceHistory.Record(path, DateTime.Today.AddDays(-400), CurrencyMode.GBP, null, before);

            var history = PriceHistory.Load(path, "£");
            Assert.Equal(new[] { 4m, 4m, 5m }, history.CollectionValue(null).Select(p => p.Value));
            Assert.Equal(2, history.CollectionValue(DateTime.Today.AddDays(-30)).Count);
            Assert.Equal(-2m, history.Moves(null).Single(m => m.Change < 0).Change);
            Assert.Equal(3, history.Cards.Count);

            Assert.Equal(new[] { 8m, 20m }, PriceHistory.Load(path, "$").CollectionValue(null).Select(p => p.Value));
            Assert.Empty(PriceHistory.Load(Path.Combine(_dir, "other.ods"), "£").CollectionValue(null));
        }

        [Fact]
        public void MovesOldHistoryNextToTheSpreadsheet()
        {
            string path = NewSheet(".ods"), other = Path.Combine(_dir, "other.ods");
            string legacy = Path.Combine(_dir, "old-history.db");
            string sheet = PriceHistory.SheetKey(path), otherSheet = PriceHistory.SheetKey(other);
            using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={legacy};Pooling=False"))
            {
                conn.Open();
                using var command = conn.CreateCommand();
                command.CommandText = $"""
                    CREATE TABLE snapshots (id INTEGER PRIMARY KEY, sheet TEXT NOT NULL, day TEXT NOT NULL, currency TEXT NOT NULL,
                        gbp TEXT, usd TEXT, value TEXT NOT NULL, UNIQUE (sheet, day));
                    CREATE TABLE cards (id INTEGER PRIMARY KEY, key TEXT NOT NULL UNIQUE, name TEXT NOT NULL, details TEXT NOT NULL);
                    CREATE TABLE prices (snapshot_id INTEGER NOT NULL, card_id INTEGER NOT NULL, price TEXT NOT NULL,
                        PRIMARY KEY (snapshot_id, card_id)) WITHOUT ROWID;
                    CREATE TABLE past_prices (sheet TEXT NOT NULL, month TEXT NOT NULL, key TEXT NOT NULL, PRIMARY KEY (sheet, month, key)) WITHOUT ROWID;
                    INSERT INTO snapshots VALUES (1, '{sheet}', '2026-01-01', 'GBP', NULL, NULL, '7'), (2, '{otherSheet}', '2026-01-01', 'GBP', NULL, NULL, '9');
                    INSERT INTO cards VALUES (1, 'k', 'Card', 'Set');
                    INSERT INTO prices VALUES (1, 1, '7'), (2, 1, '9');
                    INSERT INTO past_prices VALUES ('{sheet}', '2026-01-01', 'k');
                    """;
                command.ExecuteNonQuery();
            }

            string before = PriceHistory.LegacyPath;
            PriceHistory.LegacyPath = legacy;
            try
            {
                var history = PriceHistory.Load(path, "£");
                Assert.Equal(new HistoryPoint(new DateTime(2026, 1, 1), 7m), Assert.Single(history.CollectionValue(null)));
                Assert.Equal(7m, Assert.Single(history.CardPrices("k", null)).Value);
                Assert.True(File.Exists(PriceHistory.PathFor(path)));
                Assert.Single(PriceHistory.PastCards(path));
                Assert.True(File.Exists(legacy));

                Assert.Equal(9m, Assert.Single(PriceHistory.Load(other, "£").CollectionValue(null)).Value);
                Assert.False(File.Exists(legacy));
            }
            finally
            {
                PriceHistory.LegacyPath = before;
            }
        }

        private sealed class FakeArchive : HttpMessageHandler
        {
            private const string Archive = "N3q8ryccAAQkc/ZxBQEAAAAAAAAiAAAAAAAAAMeENekAeqciTO2NBC516eVEckPDmGMDEHVBv7hTxw9m2fhgCqnmlGjXiHaCsVKT/598nzPezx89Izf5fPXoXvwlkHpvzatuMxxeML34iZMRXj702I8b6wC56ZRAmQd5iCCYGUxbwGjQEMFjcFdIsCfGuAAAAIEzB64P1FFwvUDAkNNDxSosbqCfe2rtMXK9DT24RfM93TshDPdTX1eSkshHpMpCx+MW7mbjA47nsRzB3el+ZTlAGWbqCoJSq3hlNbLOKXcJq/BVpwO1B/31PIPr/Dhxw/xgQ8VeUdiFtrjVIZ41y4W4o57gBoNqpkJDdJqboLlwdL7rm59jejLt3mFBGj84FTpgAAAXBm8BCYCWAAcLAQABIwMBAQVdABAAAAyBggoBwNdq0gAA";

            public int Downloads { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                string url = request.RequestUri!.ToString();
                if (url.Contains("frankfurter"))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"rates":{"GBP":0.5,"USD":2}}""") });
                if (url.Contains("2026-03-01") || url.Contains("2026-02-0"))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                Downloads++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Convert.FromBase64String(Archive)) });
            }
        }

        [Fact]
        public async Task FillsInPastPrices()
        {
            string path = NewSheet(".ods", 0);
            for (int id = 1; id <= 3; id++)
            {
                CollectionWriter.AddCard(path, Printing(id) with { TcgplayerId = id == 3 ? null : 100 + id }, 0);
                CollectionWriter.Update(path, Card(path, id), "✔", null, false, null, 0);
            }
            Update(path);
            var own = CollectionReader.Read(path).Cards;
            PriceHistory.Record(path, new DateTime(2026, 5, 2), CurrencyMode.GBP, null, own);

            var site = new FakeArchive();
            PastPrices Filler() => new(new AppConfig { MaxRetries = 1 })
            {
                CreateHttp = () => new HttpClient(site, false),
                CardDatabasePath = Path.Combine(_dir, "cards.db"),
                Today = new DateTime(2026, 12, 15),
                UpdatesSavedFrom = new DateTime(2026, 5, 2)
            };
            Assert.Equal(new PastPricesResult(10, 1), await Filler().FillAsync(new[] { path }, null, CancellationToken.None));
            Assert.Equal(10, site.Downloads);

            var history = PriceHistory.Load(path, "£");
            var january = history.CollectionValue(null)[0];
            Assert.Equal(new HistoryPoint(new DateTime(2026, 1, 1), 1m + 2m + 15m), january);
            Assert.Contains(history.CollectionValue(null), p => p.Date == new DateTime(2026, 3, 2));
            Assert.Contains(history.CollectionValue(null), p => p == new HistoryPoint(new DateTime(2026, 5, 2), 30m));
            Assert.DoesNotContain(history.CollectionValue(null), p => p.Date == new DateTime(2026, 5, 1));
            Assert.Equal(2, history.Moves(null).Count);

            Assert.Equal(new PastPricesResult(0, 1), await Filler().FillAsync(new[] { path }, null, CancellationToken.None));
            Assert.Equal(10, site.Downloads);

            CollectionWriter.Update(path, Card(path, 2), "✔", null, false, 99m, 0);
            Assert.Equal(new PastPricesResult(0, 1), await Filler().FillAsync(new[] { path }, null, CancellationToken.None));
            CollectionWriter.AddCard(path, Printing(4) with { TcgplayerId = 102 }, 0);
            Assert.Equal(new PastPricesResult(10, 1), await Filler().FillAsync(new[] { path }, null, CancellationToken.None));
            CollectionWriter.Update(path, Card(path, 2), "✔", null, false, null, 0);
            Assert.Equal(new PastPricesResult(10, 1), await Filler().FillAsync(new[] { path }, null, CancellationToken.None));
            Assert.Equal(new PastPricesResult(0, 1), await Filler().FillAsync(new[] { path }, null, CancellationToken.None));
            Assert.Contains(PriceHistory.Load(path, "£").CollectionValue(null), p => p == new HistoryPoint(new DateTime(2026, 5, 2), 30m));

            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Filler().FillAsync(new[] { path }, null, cancelled.Token));
        }

        [Fact]
        public void AutoKeepsTheSheetsCurrency()
        {
            string path = NewSheet(".ods");
            Update(path, CurrencyMode.USD);
            Update(path, CurrencyMode.AUTO);
            Assert.Equal("$", CollectionReader.Read(path).CurrencySymbol);
            Assert.Equal(20m, Card(path, 1).Price);
        }

        [Fact]
        public void ChangingCurrencyCoversTheWholeXlsx()
        {
            string path = NewSheet(".xlsx");
            CollectionWriter.AddCard(path, Printing(4), 0);
            using (var pkg = new ExcelPackage(new FileInfo(path)))
            {
                var ws = pkg.Workbook.Worksheets[0];
                ws.Cells[5, 3].Value = 7;
                ws.Cells[2, 4].Value = 99.5;
                ws.Cells[2, 8].Style.Numberformat.Format = "£#,##0.00";
                ws.Cells[1, 10].Value = "Budget (£)";
                ws.Cells[2, 10].Value = 100;
                ws.Cells[3, 10].Value = "Total Cards";
                ws.Cells[4, 10].Value = 4;
                ws.Cells[5, 10].Formula = "SUM(C:C)";
                ws.Cells[5, 10].Style.Numberformat.Format = "[$£-809]#,##0.00";
                ws.Tables.Add(ws.Cells[1, 1, 5, 8], "Cards");
                ws.Cells[6, 10].Formula = "SUM(Cards[Card Price (£)])";
                pkg.Save();
            }
            Update(path, CurrencyMode.USD);
            using (var pkg = new ExcelPackage(new FileInfo(path)))
            {
                var ws = pkg.Workbook.Worksheets[0];
                Assert.Equal(28m, Convert.ToDecimal(ws.Cells[5, 3].Value));
                Assert.Equal(398m, Convert.ToDecimal(ws.Cells[2, 4].Value));
                Assert.Equal(398m, Convert.ToDecimal(ws.Cells[2, 3].Value));
                Assert.Equal("$#,##0.00", ws.Cells[2, 8].Style.Numberformat.Format);
                Assert.Equal("Budget ($)", ws.Cells[1, 10].Text);
                Assert.Equal(400m, Convert.ToDecimal(ws.Cells[2, 10].Value));
                Assert.Equal(4m, Convert.ToDecimal(ws.Cells[4, 10].Value));
                Assert.Equal("SUM(C:C)", ws.Cells[5, 10].Formula);
                Assert.Equal("\"$\"#,##0.00", ws.Cells[5, 10].Style.Numberformat.Format);
                Assert.Equal("Card Price ($)", ws.Tables["Cards"].Columns[2].Name);
                Assert.Equal("SUM(Cards[Card Price ($)])", ws.Cells[6, 10].Formula);
            }
        }

        [Fact]
        public void MissingHeadersIsAnError()
        {
            string path = Path.Combine(_dir, "empty.xlsx");
            ExcelPackage.License.SetNonCommercialPersonal("Charlie Howard");
            using (var pkg = new ExcelPackage())
            {
                pkg.Workbook.Worksheets.Add("Cards").Cells[1, 1].Value = "Nothing";
                pkg.SaveAs(new FileInfo(path));
            }
            Assert.Throws<InvalidDataException>(() => Update(path));
        }
    }
}
