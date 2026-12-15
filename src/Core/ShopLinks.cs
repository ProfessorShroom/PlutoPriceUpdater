using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

// Copyright © Charlie Howard 2025-2026 All rights reserved

namespace PlutoPrice_Updater.Core
{
    public enum Shop
    {
        TCGplayer,
        Cardmarket,
        eBay
    }

    public static class ShopLinks
    {
        public static string For(Shop shop, CardEntry card, GameType defaultGame, string currency, CardDatabase? db = null)
        {
            var game = GameTypeExtensions.ParseGame(card.Game) ?? defaultGame;
            return shop switch
            {
                Shop.TCGplayer => card.TcgplayerId is { } tcg
                    ? $"https://www.tcgplayer.com/product/{tcg}"
                    : $"https://www.tcgplayer.com/search/{TcgplayerGame(game)}/product?view=grid&q={Query(card.Name, card.SetName)}",
                Shop.Cardmarket => card.CardmarketId is { } id
                    ? $"https://www.cardmarket.com/en/{CardmarketGame(game)}/Products?idProduct={id}"
                    : $"https://www.cardmarket.com/en/{CardmarketGame(game)}/Products/Search?searchString={Query(card.Name.Length > 0 ? card.Name : card.SetCode)}",
                _ => $"https://{EbaySite(currency)}/sch/i.html?_nkw={EbayQuery(card, game, db)}"
            };
        }

        private static string EbayQuery(CardEntry card, GameType game, CardDatabase? db)
        {
            var known = db?.ShopDetails(game, card.CardmarketId, card.TcgplayerId);
            string name = card.Name.Trim().Length > 0 ? card.Name : known?.Name ?? "";
            string number = card.SetCode.Trim().Split(' ')[^1];
            string edition = Has(card.EditionWanted, "1st") ? "1st Edition" : "";
            switch (game)
            {
                case GameType.YuGiOh when card.SetCode.Trim().Length > 0:
                    return Query(card.Name, card.SetCode, YuGiOhVersion(card, known, db), edition);
                case GameType.YuGiOh:
                    return Query("Yugioh", name, card.SetName, edition);
                case GameType.MTG:
                    return Query("MTG", name, card.SetName, name.Length > 0 ? "" : number);
            }

            name = Regex.Replace(name, @"\s*[δ★◇]", "");
            string version = PokemonVersion(card, known, edition);
            if (name.Length > 0 && PrintedNumber(known?.Number ?? "", known?.Released) is { } printed)
                return Query("Pokemon", name, printed, edition, version);
            string set = Regex.Replace(card.SetName, @"\s*\(.*?\)", "").Replace("Black Star Promos", "Promo");
            return Query("Pokemon", name, set, number, edition, version);
        }

        private static bool Has(string text, string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);

        private static string YuGiOhVersion(CardEntry card, ShopCard? known, CardDatabase? db)
        {
            var versions = db?.YuGiOhVersions(card.SetCode.Trim()) ?? Array.Empty<(string SetName, string Rarity)>();
            string set = known?.SetName is { Length: > 0 } knownSet ? knownSet : card.SetName;

            string anniversary = "";
            if (versions.Any(v => Has(v.SetName, AnniversaryEdition)) && versions.Any(v => !Has(v.SetName, AnniversaryEdition)))
                anniversary = Has(set, "25th Anniversary") ? "25th" : "-25th";

            var sameSet = versions.Where(v => v.SetName == set).ToList();
            string rarity = "";
            if ((sameSet.Count > 0 ? sameSet : versions).Select(v => v.Rarity).Distinct().Count() > 1)
            {
                rarity = (known?.Rarity is { Length: > 0 } knownRarity ? knownRarity : card.Rarity.Split('(')[0]).Replace('’', '\'').Trim();
                if (rarity.EndsWith(" Rare", StringComparison.OrdinalIgnoreCase))
                    rarity = rarity[..^5];
            }
            return string.Join(' ', new[] { rarity, anniversary }.Where(w => w.Length > 0));
        }

        private const string AnniversaryEdition = "(25th Anniversary Edition)";

        private static string PokemonVersion(CardEntry card, ShopCard? known, string edition)
        {
            string set = $"{card.SetName} {known?.SetName}";
            static string Brackets(string? text) => string.Join(' ', Regex.Matches(text ?? "", @"\(([^)]*)\)").Select(m => m.Groups[1].Value));
            string finish = Brackets(card.Rarity);
            if (Brackets(known?.FullName) is var pattern && Has(pattern, "Pattern"))
                finish += " " + pattern;
            var add = new List<string>();
            var exclude = new List<string>();

            if (Has(card.Rarity, "reverse"))
                add.Add("Reverse");

            foreach (var pack in new[] { "Battle Academy", "Trick or Trade", "Prize Pack" })
                if (Has(set, pack))
                    add.Add(pack);

            foreach (var (word, search) in new[]
                     {
                         ("Master Ball", "Master Ball"), ("Poke Ball", "Poke Ball"), ("Poké Ball", "Poke Ball"), ("Cosmos", "Cosmos"),
                         ("Cracked Ice", "Cracked Ice"), ("Energy Symbol", "Energy")
                     })
                if (Has(finish, word) && !add.Contains(search))
                    add.Add(search);
            if (Has(finish, "stamp") && !Has(set, "Battle Academy") && !Has(set, "Prize Pack"))
                add.Add("Stamped");

            if (Has(set, "Shadowless") || Has(card.Rarity, "Shadowless"))
            {
                if (edition.Length == 0)
                    add.Add("Shadowless");
            }
            else if (edition.Length == 0 && known?.SetName == "Base Set")
            {
                exclude.Add("-shadowless");
            }

            if (Has(set, "World Championship") || Has(card.Rarity, "WCD"))
                add.Add("World Championship");
            else if (!Has(set, "Championship"))
                exclude.AddRange(new[] { "-championship", "-championships" });

            if (Has(set, "Jumbo"))
                add.Add("Jumbo");
            else
                exclude.Add("-jumbo");

            if (Has(set, "30th Celebration"))
                add.Add("30th Celebration");
            else if (Has(set, "Celebrations"))
                add.Add("Celebrations");
            else
                exclude.AddRange(new[] { "-celebration", "-celebrations", "-25th", "-30th" });

            return string.Join(' ', add.Concat(exclude));
        }

        internal static string? PrintedNumber(string number, DateTime? released)
        {
            if (Regex.IsMatch(number, @"^[A-Za-z]+\d+[a-z]?$"))
                return number;
            var match = Regex.Match(number, @"^([A-Za-z]*)(\d+[a-z]?)/([A-Za-z]*)(\d+)$");
            if (!match.Success)
                return null;
            string mine = match.Groups[2].Value, total = match.Groups[4].Value;
            if (match.Groups[1].Length == 0 && (released == null || released < ZeroPaddedSince))
                (mine, total) = (mine.TrimStart('0'), total.TrimStart('0'));
            return $"{match.Groups[1].Value}{mine}/{match.Groups[3].Value}{total}";
        }

        private static readonly DateTime ZeroPaddedSince = new(2020, 2, 1);

        private static string Query(params string[] parts) =>
            Uri.EscapeDataString(string.Join(' ', parts.Select(p => p.Trim()).Where(p => p.Length > 0)));

        private static string EbaySite(string currency) => CurrencyHeader.Parse(currency) switch
        {
            CurrencyMode.USD => "www.ebay.com",
            CurrencyMode.EUR => "www.ebay.de",
            _ => "www.ebay.co.uk"
        };

        private static string TcgplayerGame(GameType game) => game switch
        {
            GameType.MTG => "magic",
            GameType.Pokemon => "pokemon",
            _ => "yugioh"
        };

        private static string CardmarketGame(GameType game) => game switch
        {
            GameType.MTG => "Magic",
            GameType.Pokemon => "Pokemon",
            _ => "YuGiOh"
        };
    }
}
