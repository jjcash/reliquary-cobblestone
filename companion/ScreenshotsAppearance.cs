using Playnite.SDK;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ReliquaryCobblestone
{
    internal static class ScreenshotsAppearance
    {
        private const string ManagerType = "ScreenshotsVisualizer.Views.SsvScreenshotsManager";
        private static bool registered;

        internal static void Register(IPlayniteAPI api)
        {
            if (registered) return;
            var plugin = api.Addons?.Plugins?.FirstOrDefault(item => item.GetType().FullName ==
                "ScreenshotsVisualizer.ScreenshotsVisualizer");
            var manager = plugin?.GetType().Assembly.GetType(ManagerType);
            if (manager == null || !typeof(UserControl).IsAssignableFrom(manager)) return;
            EventManager.RegisterClassHandler(manager, FrameworkElement.LoadedEvent, new RoutedEventHandler(Apply));
            registered = true;
        }

        internal static void Apply(object sender, RoutedEventArgs args)
        {
            if (!(sender is UserControl view) || !(view.TryFindResource("ReliquaryCaptureThumb") is Style thumb)) return;

            if (!view.Resources.Contains(typeof(Thumb))) view.Resources.Add(typeof(Thumb), thumb);
            if (view.FindName("PART_GameNameFilter") is Control search &&
                view.TryFindResource("ReliquaryMainSearchBox") is Style searchStyle &&
                searchStyle.TargetType.IsInstanceOfType(search))
                search.SetResourceReference(FrameworkElement.StyleProperty, "ReliquaryMainSearchBox");

            foreach (var name in new[] { "PART_CbSortBy", "PART_CbMediaFilter" })
                if (view.FindName(name) is ComboBox combo && !combo.IsEditable)
                    combo.SetResourceReference(FrameworkElement.StyleProperty, "ReliquaryBrassCombo");

            if (view.FindName("PART_LveGames") is ListView games && games.View is GridView columns &&
                view.TryFindResource("ReliquaryCaptureHeader") is Style header)
                columns.ColumnHeaderContainerStyle = header;
        }
    }
}
