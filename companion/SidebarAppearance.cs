using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ReliquaryCobblestone
{
    internal static class SidebarAppearance
    {
        private const string DividerStyle = "ReliquarySidebarGroupDivider";
        private const string SidebarType = "Playnite.DesktopApp.Controls.Views.Sidebar";
        private static readonly ConditionalWeakTable<StackPanel, Groups> layouts = new ConditionalWeakTable<StackPanel, Groups>();
        private static readonly HashSet<string> companionIcons = new HashSet<string>(StringComparer.Ordinal)
        {
            "ReliquaryNoticeBoardIcon", "ReliquaryLibraryCheckIcon", "ReliquaryStatisticsIcon", "ReliquaryPlayNextIcon",
            "ReliquaryPlaylistsIcon"
        };
        private static bool registered;

        public static void Register()
        {
            var app = Application.Current;
            if (registered || app?.TryFindResource(DividerStyle) == null) return;
            var type = AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetType(SidebarType)).FirstOrDefault(item => item != null);
            if (type == null || !typeof(Control).IsAssignableFrom(type)) return;
            registered = true;
            EventManager.RegisterClassHandler(type, FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender, _) => Attach((Control)sender)));
            app.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => FindExisting(app.MainWindow, type)));
        }

        private static void FindExisting(DependencyObject root, Type type)
        {
            if (root == null) return;
            if (type.IsInstanceOfType(root))
            {
                Attach((Control)root);
                return;
            }
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
                FindExisting(VisualTreeHelper.GetChild(root, index), type);
        }

        private static void Attach(Control sidebar)
        {
            if (sidebar.Template?.FindName("PART_PanelSideBarItems", sidebar) is StackPanel panel &&
                panel.TryFindResource(DividerStyle) is Style)
                layouts.GetValue(panel, target => new Groups(target));
        }

        private static int Group(FrameworkElement button)
        {
            var wrapper = button.DataContext;
            var item = wrapper?.GetType().GetProperty("SideItem")?.GetValue(wrapper) as SidebarItem;
            var icon = item?.Icon as string;
            if (icon == "SidebarLibraryIcon" || icon == "SidebarStatisticsIcon") return 0;
            return icon != null && companionIcons.Contains(icon) ? 1 : 2;
        }

        private sealed class Groups
        {
            private readonly StackPanel panel;
            private readonly Separator companionDivider = CreateDivider("Cobblestone Companion");
            private readonly Separator otherDivider = CreateDivider("Other extensions");
            private FrameworkElement[][] buttons;
            private UIElement[] order;

            public Groups(StackPanel panel)
            {
                this.panel = panel;
                panel.Loaded += (_, __) => Observe();
                panel.Unloaded += (_, __) => panel.LayoutUpdated -= Arrange;
                if (panel.IsLoaded) Observe();
            }

            private void Observe()
            {
                panel.LayoutUpdated -= Arrange;
                panel.LayoutUpdated += Arrange;
                Arrange(panel, EventArgs.Empty);
            }

            private void Arrange(object sender, EventArgs args)
            {
                var children = panel.Children;
                if (order == null || children.Count != order.Length || !children.Cast<UIElement>().SequenceEqual(order))
                {
                    if (children.Count == 0 || children.Cast<UIElement>().Any(child => !(child is Button) &&
                        child != companionDivider && child != otherDivider)) return;

                    var grouped = children.OfType<Button>().ToLookup(Group);
                    buttons = new[] { grouped[0].ToArray(), grouped[1].ToArray(), grouped[2].ToArray() };
                    order = buttons[0].Concat(new[] { companionDivider }).Concat(buttons[1])
                        .Concat(new[] { otherDivider }).Concat(buttons[2]).ToArray();
                    var focused = children.OfType<Button>().FirstOrDefault(button => button.IsKeyboardFocusWithin);
                    for (var index = 0; index < order.Length; index++)
                    {
                        var desired = order[index];
                        if (index < children.Count && ReferenceEquals(children[index], desired)) continue;
                        if (children.Contains(desired)) children.Remove(desired);
                        children.Insert(index, desired);
                    }
                    if (focused != null && !focused.IsKeyboardFocusWithin) Keyboard.Focus(focused);
                }

                var playnite = buttons[0].Any(button => button.Visibility == Visibility.Visible);
                var companion = buttons[1].Any(button => button.Visibility == Visibility.Visible);
                companionDivider.Visibility = playnite && companion ? Visibility.Visible : Visibility.Collapsed;
                otherDivider.Visibility = (playnite || companion) && buttons[2].Any(button => button.Visibility == Visibility.Visible)
                    ? Visibility.Visible : Visibility.Collapsed;
            }

            private static Separator CreateDivider(string label)
            {
                var divider = new Separator { ToolTip = label, Visibility = Visibility.Collapsed };
                divider.SetResourceReference(FrameworkElement.StyleProperty, DividerStyle);
                AutomationProperties.SetName(divider, label);
                return divider;
            }
        }
    }
}
