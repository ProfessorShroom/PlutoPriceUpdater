using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PlutoPrice_Updater.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

// Copyright © Charlie Howard 2025-2026 All rights reserved

namespace PlutoPrice_Updater
{
    public partial class MainWindow : Window
    {
        private AppConfig _config = AppConfig.Load();
        private readonly List<Choice<PriceSource>> _sources = SettingsChoices.Sources();
        private readonly List<Choice<PriceType>> _priceTypes = SettingsChoices.PriceTypes();
        private readonly List<Choice<GameType>> _games = SettingsChoices.Games();
        private UpdateInfo? _update;
        private bool _installingUpdate;
        private bool _suppressCurrencyEvents;

        public MainWindow()
        {
            AppTheme.Apply(_config.DarkMode);
            InitializeComponent();

            DarkModeToggle.IsChecked = _config.DarkMode;
            DarkModeToggle.Content = _config.DarkMode ? "☀ Light" : "☾ Dark";
            DarkModeToggle.IsCheckedChanged += (_, __) =>
            {
                bool dark = DarkModeToggle.IsChecked == true;
                AppTheme.Apply(dark);
                DarkModeToggle.Content = dark ? "☀ Light" : "☾ Dark";
                var cfg = AppConfig.Load();
                cfg.DarkMode = dark;
                cfg.Save();
                _config.DarkMode = dark;
            };

            PriceSourceCombo.ItemsSource = _sources;
            PriceTypeCombo.ItemsSource = _priceTypes;
            GameCombo.ItemsSource = _games;
            ShowBarSettings(_config);
            CurrencyGbp.IsCheckedChanged += (_, __) => OnCurrencyToggled(CurrencyGbp, CurrencyMode.GBP);
            CurrencyEur.IsCheckedChanged += (_, __) => OnCurrencyToggled(CurrencyEur, CurrencyMode.EUR);
            CurrencyUsd.IsCheckedChanged += (_, __) => OnCurrencyToggled(CurrencyUsd, CurrencyMode.USD);

            VersionLink.Content = $"Version {DisplayVersion}";
            VersionLink.Click += async (_, __) => await VersionLink_Click();

            StartButton.Click += StartButton_Click;
            UpdateCurrentButton.Click += async (_, __) =>
            {
                if (Collection.CurrentPath is { } current)
                    await RunUpdatesAsync(new[] { current });
            };
            Collection.UpdateRequested += async () => await UpdateFromCollectionAsync();
            Collection.RecentFilesChanged += ShowUpdateRecent;
            ShowUpdateRecent(Collection.RecentFiles);

            CloseButton.Click += (_, __) => Close();
            SettingsButton.Click += async (_, __) => await OpenSettingsAsync();

            if (UpdateInstaller.CanCheck)
            {
                _ = CheckForUpdateAsync();
            }

            if (_config.OpenLastFileOnStartup && _config.LastFile is { } lastFile)
                _ = Collection.LoadAsync(lastFile);
        }

        private static string DisplayVersion
        {
            get
            {
                var assembly = Assembly.GetExecutingAssembly();
                string? informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0];
                return string.IsNullOrWhiteSpace(informational)
                    ? assembly.GetName().Version?.ToString(4) ?? "0.0.0.0"
                    : informational;
            }
        }

        private void ShowBarSettings(AppConfig config)
        {
            PriceSourceCombo.SelectedItem = SettingsChoices.Find(_sources, config.PriceSource, 0);
            PriceTypeCombo.SelectedItem = SettingsChoices.Find(_priceTypes, config.PriceType, 2);
            GameCombo.SelectedItem = SettingsChoices.Find(_games, config.DefaultGame, 0);
            ImagesCheck.IsChecked = config.EmbedImages;
            SetCurrencyChecked(config.CurrencyMode);
        }

        private async Task OpenSettingsAsync()
        {
            var config = AppConfig.Load();
            config.CurrencyMode = SelectedCurrency;
            config.PriceSource = ((Choice<PriceSource>)PriceSourceCombo.SelectedItem!).Value;
            config.PriceType = ((Choice<PriceType>)PriceTypeCombo.SelectedItem!).Value;
            config.DefaultGame = ((Choice<GameType>)GameCombo.SelectedItem!).Value;
            config.EmbedImages = ImagesCheck.IsChecked == true;
            config.DarkMode = DarkModeToggle.IsChecked == true;
            config.ShowPrices = Collection.ShowPrices;
            bool betasBefore = UpdateChecker.WantsBetas(config);

            if (!await new SettingsWindow(config).ShowDialog<bool>(this))
                return;

            var saved = AppConfig.Load();
            saved.CurrencyMode = config.CurrencyMode;
            saved.PriceSource = config.PriceSource;
            saved.PriceType = config.PriceType;
            saved.DefaultGame = config.DefaultGame;
            saved.EmbedImages = config.EmbedImages;
            saved.ConditionPercentages = config.ConditionPercentages;
            saved.DarkMode = config.DarkMode;
            saved.ShowPrices = config.ShowPrices;
            saved.ShowShopLinks = config.ShowShopLinks;
            saved.OpenLastFileOnStartup = config.OpenLastFileOnStartup;
            saved.BackupRetentionCount = config.BackupRetentionCount;
            saved.MaxRetries = config.MaxRetries;
            saved.RetryDelaySeconds = config.RetryDelaySeconds;
            saved.BetaUpdates = config.BetaUpdates;
            saved.Save();
            _config = saved;

            ShowBarSettings(saved);
            DarkModeToggle.IsChecked = saved.DarkMode;
            Collection.ShowPrices = saved.ShowPrices;
            Collection.ShowShopLinks = saved.ShowShopLinks;

            if (UpdateChecker.WantsBetas(saved) && !betasBefore && UpdateInstaller.CanSwitchToBetaChannel && !_installingUpdate)
            {
                await SwitchToBetaChannelAsync();
                return;
            }

            if (UpdateInstaller.CanCheck && UpdateChecker.WantsBetas(saved) != betasBefore && !_installingUpdate)
            {
                _update = null;
                VersionLink.Content = $"Version {DisplayVersion}";
                AppendLog(UpdateChecker.WantsBetas(saved)
                    ? "Beta versions turned on - checking for updates..."
                    : "Beta versions turned off - checking for updates...");
                _ = CheckForUpdateAsync();
            }
        }

        private async Task SwitchToBetaChannelAsync()
        {
            if (!StartButton.IsEnabled)
            {
                AppendLog("Beta versions turned on. Prices are still updating, so the app will move to the beta channel at the next update.");
                _ = CheckForUpdateAsync();
                return;
            }

            _installingUpdate = true;
            StartButton.IsEnabled = UpdateRecentButton.IsEnabled = UpdateCurrentButton.IsEnabled = Collection.CanUpdate = false;
            VersionLink.Content = "Moving to the beta channel...";
            try
            {
                await UpdateInstaller.SwitchToBetaChannelAsync(AppendLog);
                Close();
            }
            catch (Exception ex)
            {
                AppendLog("Couldn't move to the beta channel: " + ex.Message);
                AppendLog("The app will try again at the next update from the version link.");
                _installingUpdate = false;
                StartButton.IsEnabled = true;
                UpdateRecentButton.IsEnabled = Collection.RecentFiles.Count > 0;
                ShowUpdateCurrent();
                VersionLink.Content = $"Version {DisplayVersion}";
                _update = null;
                _ = CheckForUpdateAsync();
            }
        }

        private async Task CheckForUpdateAsync()
        {
            var current = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0, 0);
            int? beta = UpdateChecker.TryParse(DisplayVersion, out _, out var b) ? b : null;
            var update = await UpdateChecker.CheckAsync(current, beta, UpdateChecker.WantsBetas(AppConfig.Load()));

            if (update is null) return;

            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                _update = update;
                if (UpdateInstaller.CanInstall(update))
                {
                    AppendLog($"Update available: v{update.Label} - click the version link at the bottom to install it.");
                    VersionLink.Content = $"Version {DisplayVersion}  (v{update.Label} available - click to update)";
                }
                else
                {
                    AppendLog($"Update available: v{update.Label} - {UpdateInstaller.ManualDownloadUrl(update)}");
                    VersionLink.Content = $"Version {DisplayVersion}  (v{update.Label} available - click to download)";
                }
            });
        }

        private async Task VersionLink_Click()
        {
            if (_update is null)
            {
                bool isBeta = UpdateChecker.TryParse(DisplayVersion, out _, out var beta) && beta is not null;
                OpenUrl(isBeta
                    ? "https://github.com/ProfessorShroom/PlutoPriceUpdater/blob/main/CHANGELOG-BETA.md"
                    : "https://professorshroom.com/projects/PlutoPrice_Updater/#changelog");
                return;
            }

            if (!UpdateInstaller.CanInstall(_update))
            {
                OpenUrl(UpdateInstaller.ManualDownloadUrl(_update));
                return;
            }

            if (_installingUpdate)
                return;

            if (!StartButton.IsEnabled)
            {
                AppendLog("Prices are still updating - install the update once they've finished.");
                return;
            }

            _installingUpdate = true;
            StartButton.IsEnabled = UpdateRecentButton.IsEnabled = UpdateCurrentButton.IsEnabled = Collection.CanUpdate = false;
            VersionLink.Content = $"Downloading v{_update.Label}...";
            try
            {
                await UpdateInstaller.DownloadAndRunAsync(_update, AppendLog);
                Close();
            }
            catch (Exception ex)
            {
                AppendLog("Couldn't install the update: " + ex.Message);
                AppendLog($"You can download it yourself from {(OperatingSystem.IsWindows() ? _update.DownloadUrl : UpdateInstaller.ManualDownloadUrl(_update))}");
                VersionLink.Content = $"v{_update.Label} available - click to try the update again";
                _installingUpdate = false;
                StartButton.IsEnabled = true;
                UpdateRecentButton.IsEnabled = Collection.RecentFiles.Count > 0;
                ShowUpdateCurrent();
            }
        }

        private void SetCurrencyChecked(CurrencyMode mode)
        {
            _suppressCurrencyEvents = true;
            CurrencyGbp.IsChecked = mode == CurrencyMode.GBP || mode == CurrencyMode.AUTO;
            CurrencyEur.IsChecked = mode == CurrencyMode.EUR;
            CurrencyUsd.IsChecked = mode == CurrencyMode.USD;
            _suppressCurrencyEvents = false;
        }

        private CurrencyMode SelectedCurrency =>
            CurrencyEur.IsChecked == true ? CurrencyMode.EUR :
            CurrencyUsd.IsChecked == true ? CurrencyMode.USD :
            CurrencyMode.GBP;

        private void OnCurrencyToggled(ToggleButton source, CurrencyMode mode)
        {
            if (_suppressCurrencyEvents) return;
            if (source.IsChecked != true)
            {
                return;
            }

            _suppressCurrencyEvents = true;
            CurrencyGbp.IsChecked = mode == CurrencyMode.GBP;
            CurrencyEur.IsChecked = mode == CurrencyMode.EUR;
            CurrencyUsd.IsChecked = mode == CurrencyMode.USD;
            _suppressCurrencyEvents = false;
        }

        private void AppendLog(string msg)
        {
            string line = $"[{DateTime.Now:HH:mm:ss}] {msg}";
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                OutputBox.Text += line + Environment.NewLine;
                OutputBox.CaretIndex = OutputBox.Text.Length;
            });
        }

        private async void StartButton_Click(object? sender, RoutedEventArgs e)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select spreadsheet(s) to update",
                AllowMultiple = true,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Spreadsheets (*.xlsx, *.ods)") { Patterns = new[] { "*.xlsx", "*.ods" } },
                    new FilePickerFileType("Excel (*.xlsx)") { Patterns = new[] { "*.xlsx" } },
                    new FilePickerFileType("LibreOffice / OpenOffice (*.ods)") { Patterns = new[] { "*.ods" } }
                }
            });

            if (files.Count == 0)
                return;

            await RunUpdatesAsync(files.Select(f => f.Path.LocalPath).ToList());
        }

        private void ShowUpdateRecent(IReadOnlyList<string> files)
        {
            var menu = new MenuFlyout();
            foreach (string file in files)
            {
                var item = new MenuItem { Header = System.IO.Path.GetFileName(file) };
                ToolTip.SetTip(item, file);
                item.Click += async (_, __) => await RunUpdatesAsync(new[] { file });
                menu.Items.Add(item);
            }

            UpdateRecentButton.Flyout = files.Count > 0 ? menu : null;
            UpdateRecentButton.IsEnabled = files.Count > 0 && StartButton.IsEnabled;

            ShowUpdateCurrent();
        }

        private void ShowUpdateCurrent()
        {
            string? path = Collection.CurrentPath;
            UpdateCurrentButton.Content = path == null
                ? "Update Loaded File"
                : $"Update {System.IO.Path.GetFileNameWithoutExtension(path)}";
            ToolTip.SetTip(UpdateCurrentButton, path == null
                ? "Open a spreadsheet on the Collection tab first"
                : $"Update the prices in the spreadsheet open on the Collection tab ({path})");
            UpdateCurrentButton.IsEnabled = Collection.CanUpdate = path != null && StartButton.IsEnabled;
        }

        private async Task UpdateFromCollectionAsync()
        {
            if (Collection.CurrentPath is not { } path || !StartButton.IsEnabled)
                return;

            string name = System.IO.Path.GetFileName(path);
            int unpriced = 0;
            Collection.ShowUpdateMessage($"Updating prices in {name}...", error: false);
            string? error = await RunUpdatesAsync(new[] { path }, line =>
            {
                int end = line.IndexOf(" PID(s) not found", StringComparison.Ordinal);
                if (end > 0 && int.TryParse(line[..end], out int count))
                    unpriced = count;
            });
            Collection.ShowUpdateMessage(error != null ? $"{name} wasn't updated: {error}"
                : unpriced > 0 ? $"Updated {name}. No price was found for {unpriced} card{(unpriced == 1 ? "" : "s")}; the log on the Update Prices tab lists them."
                : $"Updated {name}.", error != null);
        }

        private async Task<string?> RunUpdatesAsync(IReadOnlyList<string> paths, Action<string>? watchLog = null)
        {
            if (!StartButton.IsEnabled)
                return "Prices are already updating.";

            string? error = null;
            void Log(string line)
            {
                watchLog?.Invoke(line);
                AppendLog(line);
            }

            StartButton.IsEnabled = UpdateRecentButton.IsEnabled = UpdateCurrentButton.IsEnabled = Collection.CanUpdate = false;
            try
            {
                OutputBox.Text = string.Empty;
                var selectedPriceType = ((Choice<PriceType>)PriceTypeCombo.SelectedItem!).Value;
                var selectedCurrency = SelectedCurrency;
                var selectedGame = ((Choice<GameType>)GameCombo.SelectedItem!).Value;
                var selectedSource = ((Choice<PriceSource>)PriceSourceCombo.SelectedItem!).Value;

                _config = AppConfig.Load();
                _config.CurrencyMode = selectedCurrency;
                _config.PriceType = selectedPriceType;
                _config.DefaultGame = selectedGame;
                _config.PriceSource = selectedSource;
                _config.EmbedImages = ImagesCheck.IsChecked == true;
                _config.Save();

                var updated = new List<string>();
                var failed = new List<string>();
                foreach (string path in paths)
                {
                    AppendLog($"Starting Update: {path}");

                    try
                    {
                        await Task.Run(() =>
                        {
                            new PriceUpdater(Log, _config, selectedCurrency, selectedPriceType, selectedGame, priceSourceOverride: selectedSource).Run(path);
                        });
                        updated.Add(path);
                        Collection.AddRecent(path);
                    }
                    catch (Exception ex)
                    {
                        failed.Add(path);
                        error = ex.GetBaseException().Message;
                        AppendLog($"ERROR: {System.IO.Path.GetFileName(path)} wasn't updated: {ex.GetBaseException().Message}");
                    }
                }

                AppendLog(failed.Count == 0
                    ? "All files complete."
                    : $"{updated.Count} of {paths.Count} files updated. Not updated: {string.Join(", ", failed.Select(System.IO.Path.GetFileName))}");

                string? reload = Collection.CurrentPath is { } open
                    ? updated.FirstOrDefault(p => PathsEqual(open, p))
                    : updated.LastOrDefault();
                if (reload != null)
                    await Collection.ReloadAfterUpdateAsync(reload);
            }
            catch (Exception ex)
            {
                AppendLog("ERROR: " + ex);
                error = ex.GetBaseException().Message;
            }
            finally
            {
                StartButton.IsEnabled = true;
                UpdateRecentButton.IsEnabled = Collection.RecentFiles.Count > 0;
                ShowUpdateCurrent();
            }
            return error;
        }

        private static bool PathsEqual(string a, string b) =>
            string.Equals(System.IO.Path.GetFullPath(a), System.IO.Path.GetFullPath(b),
                RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

        internal static void OpenUrl(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            }
            catch
            {
                try
                {
                    if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                        Process.Start("xdg-open", url);
                    else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                        Process.Start("open", url);
                }
                catch
                {
                }
            }
        }
    }
}
