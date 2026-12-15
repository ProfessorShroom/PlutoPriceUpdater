using Avalonia;
using Avalonia.Media;

// Copyright © Charlie Howard 2025-2026 All rights reserved

namespace PlutoPrice_Updater
{
    public static class AppFont
    {
        private const string Family = "avares://PlutoPrice-Updater/Assets/Fonts#Ubuntu";

        public static AppBuilder WithUbuntuFont(this AppBuilder builder) =>
            builder.With(new FontManagerOptions { DefaultFamilyName = Family });
    }
}
