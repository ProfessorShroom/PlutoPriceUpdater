using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

// Copyright © Charlie Howard 2025-2026 All rights reserved

namespace PlutoPrice_Updater
{
    public static class StarLabel
    {
        private const string Star = "M7.00,0.00 L8.82,4.49 L13.66,4.84 L9.95,7.96 L11.11,12.66 L7.00,10.10 L2.89,12.66 L4.05,7.96 L0.34,4.84 L5.18,4.49 Z";

        public static Control Create(string text, bool filled)
        {
            var label = new TextBlock
            {
                Text = text,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            var star = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse(Star),
                Width = 13,
                Height = 13,
                Stretch = Stretch.Uniform,
                StrokeThickness = 1.2,
                StrokeJoin = PenLineJoin.Round,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            star[!Shape.StrokeProperty] = label[!TextBlock.ForegroundProperty];
            if (filled)
                star[!Shape.FillProperty] = label[!TextBlock.ForegroundProperty];
            DockPanel.SetDock(star, Dock.Left);
            return new DockPanel { Children = { star, label } };
        }
    }
}
