using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using PlutoPrice_Updater.Core;

// Copyright © Charlie Howard 2025-2026 All rights reserved

namespace PlutoPrice_Updater
{
    public sealed class HistoryChart : Control
    {
        private static readonly IBrush Ink = Brushes.White;
        private static readonly IBrush Muted = new ImmutableSolidColorBrush(Color.Parse("#D0FFFFFF"));
        private static readonly IBrush TipBackground = new ImmutableSolidColorBrush(Color.Parse("#F0202020"));
        private static readonly IPen LinePen = new ImmutablePen(new ImmutableSolidColorBrush(Colors.White), 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        private static readonly IPen GridPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#28FFFFFF")), 1);
        private static readonly IPen CrosshairPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#80FFFFFF")), 1);

        private IReadOnlyList<HistoryPoint> _points = Array.Empty<HistoryPoint>();
        private string _currency = "";
        private int _hover = -1;

        public void Show(IReadOnlyList<HistoryPoint> points, string currency)
        {
            _points = points;
            _currency = currency;
            _hover = -1;
            InvalidateVisual();
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            HoverAt(e.GetPosition(this).X);
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            _hover = -1;
            InvalidateVisual();
        }

        internal void HoverAt(double x)
        {
            if (_points.Count == 0)
                return;
            var plot = Plot();
            _hover = Enumerable.Range(0, _points.Count).MinBy(i => Math.Abs(X(plot, _points[i].Date) - x));
            InvalidateVisual();
        }

        private static FormattedText Label(string text, IBrush brush, double size = 12, FontWeight weight = FontWeight.Normal) =>
            new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, weight: weight), size, brush);

        private (decimal Low, decimal High, decimal Step) Scale()
        {
            decimal min = _points.Min(p => p.Value), max = _points.Max(p => p.Value);
            decimal range = max - min;
            if (range == 0)
                range = Math.Max(1m, max * 0.1m);
            double rough = (double)range / 3;
            double power = Math.Pow(10, Math.Floor(Math.Log10(rough)));
            decimal step = (decimal)(power * (rough / power) switch { <= 1 => 1, <= 2 => 2, <= 5 => 5, _ => 10 });
            decimal low = Math.Floor(min / step) * step, high = Math.Ceiling(max / step) * step;
            if (low == high)
                (low, high) = (Math.Max(0, low - step), high + step);
            return (low, high, step);
        }

        private string Tick(decimal value, decimal step)
        {
            string number = value.ToString(step < 1 ? "#,0.00" : "#,0", CultureInfo.InvariantCulture);
            return _currency.Length == 1 ? _currency + number : number;
        }

        private Rect Plot()
        {
            var (_, high, step) = Scale();
            double left = Label(Tick(high, step), Muted).Width + 12;
            return new Rect(left, 12, Math.Max(1, Bounds.Width - left - 12), Math.Max(1, Bounds.Height - 40));
        }

        private double X(Rect plot, DateTime date)
        {
            double days = (_points[^1].Date - _points[0].Date).TotalDays;
            return days == 0 ? plot.Center.X : plot.X + (date - _points[0].Date).TotalDays / days * plot.Width;
        }

        public override void Render(DrawingContext context)
        {
            context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
            if (_points.Count == 0)
                return;

            var plot = Plot();
            var (low, high, step) = Scale();
            double Y(decimal value) => plot.Bottom - (double)((value - low) / (high - low)) * plot.Height;

            for (decimal tick = low; tick <= high; tick += step)
            {
                double y = Math.Round(Y(tick)) + 0.5;
                context.DrawLine(GridPen, new Point(plot.X, y), new Point(plot.Right, y));
                var label = Label(Tick(tick, step), Muted);
                context.DrawText(label, new Point(plot.X - label.Width - 8, y - label.Height / 2));
            }

            double lastRight = double.MinValue;
            int wanted = Math.Max(2, (int)(plot.Width / 140));
            foreach (int i in Enumerable.Range(0, wanted).Select(n => (int)Math.Round(n * (_points.Count - 1) / (double)(wanted - 1))).Distinct())
            {
                var label = Label(_points[i].Date.ToString("d MMM yyyy", CultureInfo.CurrentCulture), Muted);
                double x = Math.Clamp(X(plot, _points[i].Date) - label.Width / 2, 0, Math.Max(0, Bounds.Width - label.Width));
                if (x < lastRight + 16)
                    continue;
                context.DrawText(label, new Point(x, plot.Bottom + 8));
                lastRight = x + label.Width;
            }

            var places = _points.Select(p => new Point(X(plot, p.Date), Y(p.Value))).ToList();
            var line = new StreamGeometry();
            using (var pen = line.Open())
            {
                pen.BeginFigure(places[0], false);
                foreach (var place in places.Skip(1))
                    pen.LineTo(place);
                pen.EndFigure(false);
            }
            context.DrawGeometry(null, LinePen, line);
            context.DrawEllipse(Ink, null, places[^1], 4, 4);

            if (_hover < 0 || _hover >= places.Count)
                return;
            var at = places[_hover];
            context.DrawLine(CrosshairPen, new Point(at.X, plot.Y), new Point(at.X, plot.Bottom));
            context.DrawEllipse(Ink, null, at, 5, 5);

            var value = Label(CardTile.Money(_points[_hover].Value, _currency), Ink, 14, FontWeight.SemiBold);
            var date = Label(_points[_hover].Date.ToString("d MMM yyyy", CultureInfo.CurrentCulture), Muted);
            double width = Math.Max(value.Width, date.Width) + 20, height = value.Height + date.Height + 14;
            double tipX = at.X + 12 + width > Bounds.Width ? at.X - 12 - width : at.X + 12;
            var tip = new Rect(tipX, Math.Clamp(at.Y - height / 2, 0, Math.Max(0, Bounds.Height - height)), width, height);
            context.DrawRectangle(TipBackground, null, tip, 4, 4);
            context.DrawText(value, tip.TopLeft + new Point(10, 7));
            context.DrawText(date, tip.TopLeft + new Point(10, 7 + value.Height));
        }
    }
}
