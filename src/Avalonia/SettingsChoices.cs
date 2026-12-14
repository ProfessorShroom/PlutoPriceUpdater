using System.Collections.Generic;
using System.Linq;
using PlutoPrice_Updater.Core;

// Copyright © Charlie Howard 2025-2026 All rights reserved

namespace PlutoPrice_Updater
{
    internal sealed record Choice<T>(T Value, string Text)
    {
        public override string ToString() => Text;
    }

    internal static class SettingsChoices
    {
        public static List<Choice<PriceSource>> Sources() => new()
        {
            new(PriceSource.TCGplayer, "TCGPlayer (Cardmarket backup)"),
            new(PriceSource.Cardmarket, "Cardmarket only"),
        };

        public static List<Choice<PriceType>> PriceTypes() => new()
        {
            new(PriceType.trend, "Trend"),
            new(PriceType.avg7, "7-Day Average"),
            new(PriceType.avg30, "30-Day Average"),
        };

        public static List<Choice<GameType>> Games() => new()
        {
            new(GameType.YuGiOh, GameType.YuGiOh.DisplayName()),
            new(GameType.MTG, GameType.MTG.DisplayName()),
            new(GameType.Pokemon, GameType.Pokemon.DisplayName()),
        };

        public static List<Choice<CurrencyMode>> Currencies() => new()
        {
            new(CurrencyMode.GBP, "£  British pound"),
            new(CurrencyMode.EUR, "€  Euro"),
            new(CurrencyMode.USD, "$  US dollar"),
        };

        public static Choice<T> Find<T>(List<Choice<T>> items, T value, int fallback) =>
            items.FirstOrDefault(i => EqualityComparer<T>.Default.Equals(i.Value, value)) ?? items[fallback];
    }
}
