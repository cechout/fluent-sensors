using Microsoft.UI.Xaml.Controls;
using System;
using Windows.Foundation;


namespace FluentSensors.Common.UI
{
    // the title fit:
    // what a narrow title shows in the room it has (Daniel, 2026-12-28): the whole name, cut with an ellipsis by the
    // platform down to its first letter and the ellipsis ("C…"), then the first letter alone ("C"), then nothing; the
    // platform alone would end on a lone ellipsis, which reads as noise
    public static class TitleFit
    {
        private static readonly TextBlock Probe = new() { TextWrapping = Microsoft.UI.Xaml.TextWrapping.NoWrap };

        // the text for the given room in DIP, measured in the font of text
        public static string Fit(TextBlock text, string fullText, double room)
        {
            if (string.IsNullOrEmpty(fullText) || double.IsNaN(room) || room <= 0) return fullText ?? string.Empty;

            string first = fullText[..1];
            if (fullText.Length == 1 || Measure(text, first + "\u2026") <= room) return fullText;

            return Measure(text, first) <= room ? first : string.Empty;
        }

        // the width text would take in the font of like
        public static double Measure(TextBlock like, string text)
        {
            Probe.FontFamily = like.FontFamily;
            Probe.FontSize = like.FontSize;
            Probe.FontWeight = like.FontWeight;
            Probe.CharacterSpacing = like.CharacterSpacing;
            Probe.Text = text;
            Probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return Math.Ceiling(Probe.DesiredSize.Width);
        }
    }
}
