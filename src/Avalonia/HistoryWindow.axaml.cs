using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PlutoPrice_Updater.Core;

// Copyright © Charlie Howard 2025-2026 All rights reserved

namespace PlutoPrice_Updater
{
    public partial class HistoryWindow : Window
    {
        private const int MovesShown = 25;

        private readonly PriceHistory _history;
        private readonly string _currency;
        private readonly List<Choice<HistoryCard?>> _items;

        public HistoryWindow() : this(new PriceHistory(), "", "")
        {
        }

        public HistoryWindow(PriceHistory history, string sheetName, string currency)
        {
            _history = history;
            _currency = currency;
            InitializeComponent();
            if (sheetName.Length > 0)
                Title = $"Price history of {sheetName} - PlutoPrice Updater";

            _items = history.Cards.Select(c => new Choice<HistoryCard?>(c, c.Details.Length > 0 ? $"{c.Name} · {c.Details}" : c.Name))
                .Prepend(new Choice<HistoryCard?>(null, "Collection value (owned cards)")).ToList();
            ShowCombo.ItemsSource = _items;
            ShowCombo.SelectedIndex = 0;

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
            ShowChart();
            ShowMoves();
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
                ? "Nothing saved yet. Update this spreadsheet's prices and they'll be saved here each time."
                : $"Prices were first saved on {points[0].Date:d MMM yyyy}. The chart appears once you've updated on another day.";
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
