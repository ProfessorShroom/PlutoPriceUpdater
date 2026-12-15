using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

// Copyright © Charlie Howard 2025-2026 All rights reserved

namespace PlutoPrice_Updater.Core
{
    internal static class CurrencyHeader
    {
        private static readonly Regex InFormat = new(@"\[\$(?<symbol>[^\]-]*)(?:-[^\]]*)?\]|(?<symbol>US\$|[£€$]|\b(?:GBP|EUR|USD)\b)");

        public static CurrencyMode? Parse(string currency) => currency.Trim().ToUpperInvariant() switch
        {
            "£" or "GBP" => CurrencyMode.GBP,
            "€" or "EUR" => CurrencyMode.EUR,
            "$" or "US$" or "USD" => CurrencyMode.USD,
            _ => null
        };

        public static CurrencyMode? FromHeading(string heading)
        {
            int open = heading.LastIndexOf('(');
            int close = heading.LastIndexOf(')');
            return open >= 0 && close > open ? Parse(heading[(open + 1)..close]) : null;
        }

        public static string? Relabel(string heading, CurrencyMode target)
        {
            if (FromHeading(heading) is not { } now || now == target)
                return null;

            int open = heading.LastIndexOf('(');
            int close = heading.LastIndexOf(')');
            return heading[..(open + 1)] + Label(heading[(open + 1)..close], target) + heading[close..];
        }

        public static CurrencyMode? FromFormat(string format) =>
            InFormat.Matches(format).Select(m => Parse(m.Groups["symbol"].Value)).FirstOrDefault(c => c != null);

        public static string ChangeFormat(string format, CurrencyMode target) => InFormat.Replace(format, m =>
        {
            string symbol = m.Groups["symbol"].Value;
            if (Parse(symbol) is not { } now || now == target)
                return m.Value;
            string label = Label(symbol, target);
            return m.Value[0] == '[' ? $"\"{label}\"" : label;
        });

        public static string Label(string like, CurrencyMode target)
        {
            bool code = like.Trim().Length == 3 && like.Trim().All(char.IsLetter);
            return target switch
            {
                CurrencyMode.EUR => code ? "EUR" : "€",
                CurrencyMode.USD => code ? "USD" : "$",
                _ => code ? "GBP" : "£"
            };
        }
    }

    internal static class CurrencyConverter
    {
        public static int Convert(ISheet ws, CollectionReader.HeaderInfo header, CurrencyMode target, Func<CurrencyMode, decimal> rateFrom)
        {
            int lastRow = ws.LastRow, lastCol = ws.LastCol;
            var sheetCurrency = CurrencyHeader.Parse(header.Currency);
            var amountCols = new[] { "price", "override", "bought" }
                .Where(header.Cols.ContainsKey).Select(k => header.Cols[k])
                .ToDictionary(c => c, c => CurrencyHeader.FromHeading(ws.GetText(header.Row, c)) ?? sheetCurrency);
            var above = new CurrencyMode?[lastCol + 1];
            var headings = new List<(int Row, int Col, string Text)>();
            int converted = 0;

            for (int r = 1; r <= lastRow; r++)
            {
                for (int c = 1; c <= lastCol; c++)
                {
                    if (ws.HasFormula(r, c))
                        continue;

                    bool isAmount = r > header.Row && amountCols.ContainsKey(c);
                    decimal? number = ws.GetNumber(r, c);
                    string text = number == null ? ws.GetText(r, c).Trim() : "";
                    CurrencyMode? from;

                    if (number != null)
                    {
                        from = isAmount ? amountCols[c] ?? ws.GetFormatCurrency(r, c) : above[c] ?? ws.GetFormatCurrency(r, c);
                    }
                    else if (isAmount)
                    {
                        number = CollectionReader.ParseMoney(text);
                        from = CurrencyHeader.FromFormat(text) ?? amountCols[c];
                    }
                    else
                    {
                        if (text.Length == 0)
                            continue;
                        above[c] = CurrencyHeader.FromHeading(text);
                        if (CurrencyHeader.Relabel(text, target) is { } relabelled)
                            headings.Add((r, c, relabelled));
                        continue;
                    }

                    if (number is not { } amount || from is not { } currency || currency == target)
                        continue;
                    ws.SetNumber(r, c, Math.Round(amount * rateFrom(currency), 2));
                    converted++;
                }
            }

            foreach (var (r, c, text) in headings)
                ws.SetHeading(r, c, text);
            ws.ChangeFormatCurrency(target);
            return headings.Count + converted;
        }
    }
}
