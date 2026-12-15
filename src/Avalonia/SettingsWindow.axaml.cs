using System;
using Avalonia.Controls;
using PlutoPrice_Updater.Core;

// Copyright © Charlie Howard 2025-2026 All rights reserved

namespace PlutoPrice_Updater
{
    public partial class SettingsWindow : Window
    {
        private readonly AppConfig _config;
        private readonly NumericUpDown[] _conditionBoxes;
        private static readonly CardCondition[] Conditions =
            { CardCondition.NM, CardCondition.LP, CardCondition.MP, CardCondition.HP, CardCondition.DMG };

        public SettingsWindow() : this(new AppConfig())
        {
        }

        public SettingsWindow(AppConfig config)
        {
            _config = config;
            InitializeComponent();
            _conditionBoxes = new[] { NmBox, LpBox, MpBox, HpBox, DmgBox };

            var currencies = SettingsChoices.Currencies();
            CurrencyCombo.ItemsSource = currencies;
            CurrencyCombo.SelectedItem = SettingsChoices.Find(currencies, config.CurrencyMode == CurrencyMode.AUTO ? CurrencyMode.GBP : config.CurrencyMode, 0);

            var sources = SettingsChoices.Sources();
            SourceCombo.ItemsSource = sources;
            SourceCombo.SelectedItem = SettingsChoices.Find(sources, config.PriceSource, 0);

            var types = SettingsChoices.PriceTypes();
            TypeCombo.ItemsSource = types;
            TypeCombo.SelectedItem = SettingsChoices.Find(types, config.PriceType, 2);

            var games = SettingsChoices.Games();
            GameCombo.ItemsSource = games;
            GameCombo.SelectedItem = SettingsChoices.Find(games, config.DefaultGame, 0);

            ImagesCheck.IsChecked = config.EmbedImages;
            ShowConditions(config.ConditionPercentages);
            ResetConditionsButton.Click += (_, __) => ShowConditions(CardConditions.DefaultPercentages());

            DarkModeCheck.IsChecked = config.DarkMode;
            ShowPricesCheck.IsChecked = config.ShowPrices;
            ShopLinksCheck.IsChecked = config.ShowShopLinks;
            OpenLastCheck.IsChecked = config.OpenLastFileOnStartup;

            BackupsBox.Value = Math.Max(0, config.BackupRetentionCount);
            RetriesBox.Value = Math.Clamp(config.MaxRetries, 0, 10);
            RetryDelayBox.Value = (decimal)Math.Clamp(config.RetryDelaySeconds, 0, 60);

            if (UpdateInstaller.IsFlatpak)
            {
                ChannelText.Text = UpdateInstaller.FlatpakBranch == "beta"
                    ? "This copy is on the beta channel."
                    : "This copy is on the full-release channel.";
                ChannelText.IsVisible = true;
            }
            BetaCheck.IsEnabled = UpdateInstaller.CanCheck;
            BetaCheck.IsChecked = UpdateInstaller.CanCheck && UpdateChecker.WantsBetas(config);
            BetaHint.Text = UpdateInstaller.CanCheck
                ? BetaText()
                : "This copy can't check for updates. Install the Flatpak to get updates and betas: see Installing and updating in the README.";

            SaveButton.Click += (_, __) => { Apply(); Close(true); };
            CancelButton.Click += (_, __) => Close(false);
        }

        private static string BetaText()
        {
            string what = "Betas are early versions of the next release, to try new features before everyone else. With this on, you're offered each new beta and each full release, whichever is newer. With it off, you're only offered full releases; if you're on a beta, you stay on it until the next full release comes out.";
            return UpdateInstaller.IsFlatpak
                ? what + " On Linux, turning this on moves the app to the beta channel of its Flatpak repository straight away (it closes and reopens), and from then on flatpak update, GNOME Software and Discover give you betas too. Turning it off moves it back to full releases at the next full release."
                : what;
        }

        private void ShowConditions(System.Collections.Generic.Dictionary<CardCondition, decimal> percentages)
        {
            var defaults = CardConditions.DefaultPercentages();
            for (int i = 0; i < Conditions.Length; i++)
                _conditionBoxes[i].Value = percentages.TryGetValue(Conditions[i], out var pct) ? pct : defaults[Conditions[i]];
        }

        private void Apply()
        {
            _config.CurrencyMode = ((Choice<CurrencyMode>)CurrencyCombo.SelectedItem!).Value;
            _config.PriceSource = ((Choice<PriceSource>)SourceCombo.SelectedItem!).Value;
            _config.PriceType = ((Choice<PriceType>)TypeCombo.SelectedItem!).Value;
            _config.DefaultGame = ((Choice<GameType>)GameCombo.SelectedItem!).Value;
            _config.EmbedImages = ImagesCheck.IsChecked == true;

            var defaults = CardConditions.DefaultPercentages();
            for (int i = 0; i < Conditions.Length; i++)
                _config.ConditionPercentages[Conditions[i]] = _conditionBoxes[i].Value ?? defaults[Conditions[i]];

            _config.DarkMode = DarkModeCheck.IsChecked == true;
            _config.ShowPrices = ShowPricesCheck.IsChecked == true;
            _config.ShowShopLinks = ShopLinksCheck.IsChecked == true;
            _config.OpenLastFileOnStartup = OpenLastCheck.IsChecked == true;

            _config.BackupRetentionCount = (int)(BackupsBox.Value ?? 5);
            _config.MaxRetries = (int)(RetriesBox.Value ?? 3);
            _config.RetryDelaySeconds = (double)(RetryDelayBox.Value ?? 2);

            if (UpdateInstaller.CanCheck)
                _config.BetaUpdates = BetaCheck.IsChecked == true;
        }
    }
}
