using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using PlutoPrice_Updater.Core;

// Copyright © Charlie Howard 2025-2026 All rights reserved

namespace PlutoPrice_Updater
{
    public partial class HistoryWindow : Window
    {
        private const int MovesShown = 25;

        private readonly string _path;
        private readonly string _currency;
        private PriceHistory _history;
        private List<Choice<HistoryCard?>> _items = new();
        private CancellationTokenSource? _filling;

        public HistoryWindow() : this(new PriceHistory(), "", "")
        {
        }

        public HistoryWindow(PriceHistory history, string path, string currency)
        {
            _history = history;
            _path = path;
            _currency = currency;
            InitializeComponent();
            if (path.Length > 0)
                Title = $"Price history of {Path.GetFileNameWithoutExtension(path)} - PlutoPrice Updater";
            FillButton.IsEnabled = path.Length > 0;
            ShowCards();

            PeriodCombo.ItemsSource = new List<Choice<int?>>
            {
                new(30, "Last 30 days"),
                new(90, "Last 90 days"),
                new(365, "Last year"),
                new(null, "All time")
            };
            PeriodCombo.SelectedIndex = 3;

            ShowCombo.SelectionChanged += (_, __) => ShowChart();
            PeriodCombo.SelectionChanged += (_, __) => { ShowChart(); ShowMoves(); };
            FillButton.Click += async (_, __) =>
            {
                if (_filling is { } running)
                    running.Cancel();
                else
                    await FillAsync();
            };
            Closed += (_, __) => _filling?.Cancel();
            ShowChart();
            ShowMoves();
        }

        private void ShowCards()
        {
            string? selected = (ShowCombo.SelectedItem as Choice<HistoryCard?>)?.Value?.Key;
            _items = _history.Cards.Select(c => new Choice<HistoryCard?>(c, c.Details.Length > 0 ? $"{c.Name} · {c.Details}" : c.Name))
                .Prepend(new Choice<HistoryCard?>(null, "Collection value (owned cards)")).ToList();
            ShowCombo.ItemsSource = _items;
            ShowCombo.SelectedIndex = Math.Max(0, _items.FindIndex(i => i.Value?.Key == selected));
        }

        private async Task FillAsync()
        {
            using var cancel = new CancellationTokenSource();
            _filling = cancel;
            FillButton.Content = "Cancel";
            FillStatus.IsVisible = true;
            FillStatus.Text = "Reading your spreadsheets...";
            try
            {
                var result = await Task.Run(() =>
                {
                    var config = AppConfig.Load();
                    return new PastPrices(config).FillAsync(PastPrices.Spreadsheets(config, _path),
                        (month, of) => Dispatcher.UIThread.Post(() =>
                        {
                            if (_filling == cancel && !cancel.IsCancellationRequested)
                                FillStatus.Text = $"Getting month {month} of {of}...";
                        }), cancel.Token);
                });
                FillStatus.Text = result switch
                {
                    { Filled: 0, Unavailable: 0 } => "There was nothing to fill in. Either you already have the last year's prices, or none of these cards could be matched to TCGplayer.",
                    { Filled: 0 } => "No past prices were available. Try again later.",
                    { Unavailable: > 0 } => $"Filled in {result.Filled} month(s). {result.Unavailable} weren't available.",
                    _ => $"Filled in {result.Filled} month(s)."
                };
            }
            catch (OperationCanceledException)
            {
                FillStatus.Text = "Cancelled. Any months already filled in were kept.";
            }
            catch (Exception ex)
            {
                FillStatus.Text = $"Couldn't get all the past prices: {ex.GetBaseException().Message} Any months already filled in were kept.";
            }
            finally
            {
                _filling = null;
                FillButton.Content = "Fill in past prices";
            }

            try
            {
                _history = await Task.Run(() => PriceHistory.Load(PriceHistory.DefaultPath, _path, _currency));
                ShowCards();
                ShowChart();
                ShowMoves();
            }
            catch (Exception ex)
            {
                FillStatus.Text = $"Couldn't open the price history: {ex.Message}";
            }
        }

        private DateTime? From =>
            PeriodCombo.SelectedItem is Choice<int?> { Value: { } days } ? DateTime.Today.AddDays(-days) : null;

        private string Change(decimal change, decimal? percent)
        {
            string sign = change > 0 ? "+" : change < 0 ? "-" : "";
            string text = sign + CardTile.Money(Math.Abs(change), _currency);
            return percent is { } p ? $"{text} ({sign}{Math.Abs(p):0.#}%)" : text;
        }

        private void ShowChart()
        {
            var choice = ShowCombo.SelectedItem as Choice<HistoryCard?> ?? _items[0];
            var points = choice.Value is { } card ? _history.CardPrices(card.Key, From) : _history.CollectionValue(From);

            ChartTitle.Text = choice.ToString();
            ValueText.Text = points.Count > 0 ? CardTile.Money(points[^1].Value, _currency) : "-";
            ChangeText.IsVisible = points.Count > 1;
            if (points.Count > 1)
            {
                var move = new PriceMove(new HistoryCard("", "", ""), points[0].Value, points[^1].Value);
                ChangeText.Text = $"{Change(move.Change, move.Percent)} since {points[0].Date:d MMM yyyy}";
            }

            Chart.IsVisible = points.Count > 1;
            Chart.Show(points, _currency);
            EmptyText.IsVisible = points.Count < 2;
            EmptyText.Text = points.Count == 0
                ? "Nothing saved yet. Update this spreadsheet's prices and they'll be saved here each time, or press Fill in past prices."
                : $"Prices were first saved on {points[0].Date:d MMM yyyy}. The chart appears once you've updated on another day, or press Fill in past prices.";
        }

        private void ShowMoves()
        {
            var moves = _history.Moves(From);
            Fill(Risers, moves.Where(m => m.Change > 0).OrderByDescending(m => m.Change), "No cards have gone up.");
            Fill(Fallers, moves.Where(m => m.Change < 0).OrderBy(m => m.Change), "No cards have gone down.");
        }

        private void Fill(StackPanel panel, IEnumerable<PriceMove> moves, string empty)
        {
            panel.Children.Clear();
            foreach (var move in moves.Take(MovesShown))
            {
                var name = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = move.Card.Name, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = move.Card.Details, Classes = { "muted" }, TextTrimming = TextTrimming.CharacterEllipsis }
                    }
                };
                var change = new StackPanel
                {
                    Margin = new Avalonia.Thickness(12, 0, 0, 0),
                    Children =
                    {
                        new TextBlock { Text = Change(move.Change, move.Percent), HorizontalAlignment = HorizontalAlignment.Right },
                        new TextBlock
                        {
                            Text = $"{CardTile.Money(move.Old, _currency)} → {CardTile.Money(move.New, _currency)}",
                            Classes = { "muted" },
                            HorizontalAlignment = HorizontalAlignment.Right
                        }
                    }
                };
                Grid.SetColumn(change, 1);
                var button = new Button
                {
                    Classes = { "move" },
                    Content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { name, change } }
                };
                ToolTip.SetTip(button, "Show this card's prices on the chart");
                button.Click += (_, __) => ShowCombo.SelectedItem = _items.FirstOrDefault(i => i.Value?.Key == move.Card.Key);
                panel.Children.Add(button);
            }
            if (panel.Children.Count == 0)
                panel.Children.Add(new TextBlock { Text = empty, Classes = { "muted" } });
        }
    }
}
