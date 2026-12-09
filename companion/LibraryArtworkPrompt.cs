using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Text;
using System.Text.RegularExpressions;

namespace ReliquaryCobblestone
{
    internal static class LibraryArtworkPrompt
    {
        private static readonly Regex Whitespace = new Regex(@"\s+", RegexOptions.Compiled);
        private static readonly Regex Links = new Regex(@"\b(?:https?://|file://|www\.)[^\s]+",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static string Build(IPlayniteAPI api, Game game, LibraryField field)
        {
            var size = LibraryMediaTemplate.Dimensions(field);
            var dimensions = $"{size.Width:0} × {size.Height:0} px";
            var prompt = new StringBuilder();
            switch (field)
            {
                case LibraryField.Icon:
                    prompt.AppendLine($"Create an original square game library icon (1:1, {dimensions}).");
                    prompt.AppendLine("Use one bold, centered emblem with a clear silhouette and strong contrast at 48 px. " +
                        "Keep space around the emblem so it survives a tight crop. Use a transparent background if supported, " +
                        "or a simple solid backdrop. Keep the icon free of text and watermarks.");
                    break;
                case LibraryField.Cover:
                    prompt.AppendLine($"Create an original portrait game library cover (2:3, {dimensions}).");
                    prompt.AppendLine("Use a strong central subject with clear foreground, midground, and background. " +
                        "Keep the focal point legible in a small cover grid and leave space around the edges for cropping. " +
                        "Use the exact game title once if you can render it legibly. Otherwise leave a clean title area. " +
                        "Leave out platform badges, publisher logos, and watermarks.");
                    break;
                case LibraryField.Background:
                    prompt.AppendLine($"Create an original widescreen game library background (16:9, {dimensions}).");
                    prompt.AppendLine("Use a wide establishing scene with its strongest focal point toward the right. " +
                        "Keep the left and lower edge subdued so game titles and interface text read clearly over the image. " +
                        "Allow room for a shallow banner crop and keep the art free of text, logos, and watermarks.");
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(field));
            }

            prompt.AppendLine();
            prompt.AppendLine("Use the following game context as reference for the setting, subject, and mood.");
            var title = Compact(game.Name, 160);
            if (title.Length > 0) prompt.AppendLine("Game title · " + title);
            foreach (var line in LibraryMediaTemplate.MetadataLines(api, game))
                prompt.AppendLine(Compact(line, 220));
            var description = Compact(AuditGame.PlainDescription(game.Description), 520);
            if (description.Length > 0) prompt.AppendLine("Game description excerpt · " + description);
            return prompt.ToString().TrimEnd();
        }

        private static string Compact(string value, int limit)
        {
            var text = Whitespace.Replace(Links.Replace(value ?? "", ""), " ").Trim();
            if (text.Length <= limit) return text;
            var end = char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit;
            return text.Substring(0, end).TrimEnd() + "…";
        }
    }
}
