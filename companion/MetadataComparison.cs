using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace ReliquaryCobblestone
{
    internal sealed class MetadataComparison
    {
        private readonly IPlayniteAPI api;
        private readonly MetadataSources sources;
        private readonly Game original;
        private readonly Grid layout;
        private readonly ComboBox sourcePicker;
        private readonly TextBlock status;
        private readonly Button save;
        private readonly CheckBox name;
        private readonly CheckBox date;
        private readonly CheckBox categories;
        private readonly HashSet<Guid> originalCategories;
        private readonly Dictionary<Guid, string> categoryNames;
        private readonly HashSet<Guid> proposedCategories;
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private Proposal proposal;
        private bool loading;

        public MetadataComparison(IPlayniteAPI api, MetadataSources sources, Game game)
        {
            this.api = api;
            this.sources = sources;
            original = game.GetCopy();
            originalCategories = new HashSet<Guid>(original.CategoryIds ?? Enumerable.Empty<Guid>());
            proposedCategories = new HashSet<Guid>(originalCategories);
            categoryNames = (api.Database.Categories ?? Enumerable.Empty<Category>())
                .ToDictionary(category => category.Id, category => ValueOrBlank(category.Name));
            layout = JournalUi.LoadLayout("MetadataComparison");
            sourcePicker = Get<ComboBox>("ComparisonProvider");
            status = Get<TextBlock>("ComparisonStatus");
            save = Get<Button>("SaveComparison");
            name = Get<CheckBox>("ApplyName");
            date = Get<CheckBox>("ApplyReleaseDate");
            categories = Get<CheckBox>("ApplyCategories");
            foreach (var approval in new[] { name, date, categories })
            {
                approval.Checked += (_, __) => UpdateApplyButton();
                approval.Unchecked += (_, __) => UpdateApplyButton();
            }
            Get<TextBlock>("ComparisonTitle").Text = original.Name;
            Get<TextBlock>("ComparisonTitle").ToolTip = original.Name;
            Get<TextBlock>("CurrentName").Text = ValueOrBlank(original.Name);
            Get<TextBlock>("CurrentReleaseDate").Text = ValueOrBlank(original.ReleaseDate?.ToString());
            Get<TextBlock>("CurrentCategories").Text = CategorySummary(originalCategories);
            ConfigureCategories();
            ConfigureSources();
            UpdateComparison();
        }

        public bool Open(Window owner)
        {
            var window = JournalUi.Window(api, "Compare metadata", owner, 730, 480);
            window.MinWidth = 465;
            window.MinHeight = 350;
            window.Content = layout;
            save.Click += (_, __) =>
            {
                if (Apply()) window.DialogResult = true;
            };
            try
            {
                return window.ShowDialog() == true;
            }
            finally
            {
                lifetime.Cancel();
                lifetime.Dispose();
            }
        }

        private void ConfigureSources()
        {
            try
            {
                sourcePicker.ItemsSource = sources.For(MetadataField.Name, MetadataField.ReleaseDate);
            }
            catch (Exception error)
            {
                LogManager.GetLogger().Error(error, "Could not list providers for metadata comparison.");
            }
            sourcePicker.DisplayMemberPath = nameof(MetadataPlugin.Name);
            sourcePicker.SelectedIndex = sourcePicker.Items.Count == 0 ? -1 : 0;
            sourcePicker.IsEnabled = Get<Button>("FetchProposal").IsEnabled = sourcePicker.SelectedIndex >= 0;
            status.Text = sourcePicker.IsEnabled
                ? "Fetch a proposal or choose local categories."
                : "No installed provider offers a name or release date. You can still compare local categories.";
            sourcePicker.SelectionChanged += (_, __) =>
            {
                proposal = null;
                status.Text = "Fetch a proposal or choose local categories.";
                UpdateComparison();
            };
            Get<Button>("FetchProposal").Click += (_, __) => Fetch();
        }

        private void ConfigureCategories()
        {
            var button = Get<Button>("ToggleCategories");
            button.IsEnabled = categoryNames.Count > 0;
            var editor = Get<Border>("CategoryEditor");
            button.Click += (_, __) =>
            {
                var expand = editor.Visibility != Visibility.Visible;
                editor.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
                button.Content = expand ? "Hide Categories" : "Choose Categories";
                if (expand) Get<TextBox>("CategorySearch").Focus();
            };
            var options = categoryNames.OrderBy(category => category.Value).Select(category =>
                new CategoryChoice(category.Key, category.Value, proposedCategories.Contains(category.Key), SetCategory)).ToList();
            var search = Get<TextBox>("CategorySearch");
            var view = CollectionViewSource.GetDefaultView(options);
            view.Filter = item => ((CategoryChoice)item).Name.IndexOf(search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0;
            search.TextChanged += (_, __) => view.Refresh();
            Get<ItemsControl>("CategoryChoices").ItemsSource = view;
        }

        private void SetCategory(Guid id, bool selected)
        {
            if (selected) proposedCategories.Add(id);
            else proposedCategories.Remove(id);
            UpdateComparison();
        }

        private async void Fetch()
        {
            if (loading || !(sourcePicker.SelectedItem is MetadataPlugin plugin)) return;
            var token = lifetime.Token;
            loading = true;
            proposal = null;
            sourcePicker.IsEnabled = Get<Button>("FetchProposal").IsEnabled = false;
            status.Text = "Fetching a proposal…";
            UpdateComparison();
            try
            {
                var result = await sources.Read(plugin, original.GetCopy(), token, (provider, args) =>
                {
                    var available = provider.AvailableFields ?? new List<MetadataField>();
                    return new Proposal
                    {
                        Name = available.Contains(MetadataField.Name) ? provider.GetName(args)?.Trim() : null,
                        Date = available.Contains(MetadataField.ReleaseDate) ? provider.GetReleaseDate(args) : null
                    };
                });
                if (token.IsCancellationRequested) return;
                proposal = result;
                status.Text = NameChanged || DateChanged
                    ? "Check the fields you want to apply."
                    : "This source returned no changes to the name or release date.";
            }
            catch (Exception error)
            {
                if (token.IsCancellationRequested) return;
                LogManager.GetLogger().Error(error, "Could not fetch a metadata comparison proposal.");
                status.Text = "The provider could not return a proposal. You can retry or choose another source.";
            }
            finally
            {
                if (!token.IsCancellationRequested)
                {
                    loading = false;
                    sourcePicker.IsEnabled = Get<Button>("FetchProposal").IsEnabled = true;
                    UpdateComparison();
                }
            }
        }

        private bool NameChanged => !string.IsNullOrWhiteSpace(proposal?.Name) &&
            !string.Equals(proposal.Name, original.Name, StringComparison.Ordinal);
        private bool DateChanged => proposal?.Date != null && !Equals(proposal.Date, original.ReleaseDate);
        private bool CategoriesChanged => !originalCategories.SetEquals(proposedCategories);

        private void UpdateComparison()
        {
            Get<TextBlock>("ProposedName").Text = proposal?.Name ?? "No suggestion";
            Get<TextBlock>("ProposedReleaseDate").Text = proposal?.Date?.ToString() ?? "No suggestion";
            Get<TextBlock>("ProposedCategories").Text = CategoriesChanged ? CategorySummary(proposedCategories) : "Same as current";
            UpdateApproval(name, NameChanged);
            UpdateApproval(date, DateChanged);
            UpdateApproval(categories, CategoriesChanged);
            UpdateApplyButton();
        }

        private static void UpdateApproval(CheckBox approval, bool changed)
        {
            if (!changed) approval.IsChecked = false;
            approval.IsEnabled = changed;
        }

        private void UpdateApplyButton() => save.IsEnabled = !loading &&
            (name.IsChecked == true || date.IsChecked == true || categories.IsChecked == true);

        private bool Apply()
        {
            if (!save.IsEnabled) return false;
            var applyName = NameChanged && name.IsChecked == true;
            var applyDate = DateChanged && date.IsChecked == true;
            var applyCategories = CategoriesChanged && categories.IsChecked == true;
            if (!applyName && !applyDate && !applyCategories) return false;
            try
            {
                var current = api.Database.Games[original.Id];
                if (current == null || current.Hidden ||
                    (applyName && !string.Equals(current.Name, original.Name, StringComparison.Ordinal)) ||
                    (applyDate && !Equals(current.ReleaseDate, original.ReleaseDate)) ||
                    (applyCategories && (!originalCategories.SetEquals(current.CategoryIds ?? Enumerable.Empty<Guid>()) ||
                        proposedCategories.Except(originalCategories).Any(id => api.Database.Categories[id] == null))))
                {
                    status.Text = "An approved field or category changed in Playnite. Reopen the comparison to review it.";
                    return false;
                }
                var copy = current.GetCopy();
                if (applyName) copy.Name = proposal.Name;
                if (applyDate) copy.ReleaseDate = proposal.Date;
                if (applyCategories) copy.CategoryIds = proposedCategories.ToList();
                api.Database.Games.Update(copy);
                return true;
            }
            catch (Exception error)
            {
                LogManager.GetLogger().Error(error, "Could not apply the metadata comparison.");
                status.Text = "Playnite could not save the selected fields.";
                return false;
            }
        }

        private string CategorySummary(HashSet<Guid> ids)
        {
            var names = ids.Select(id => categoryNames.TryGetValue(id, out var value) ? value : "Unavailable category")
                .OrderBy(value => value).ToArray();
            return names.Length == 0 ? "None" : string.Join(", ", names);
        }

        private static string ValueOrBlank(string value) => string.IsNullOrWhiteSpace(value) ? "Not set" : value;
        private T Get<T>(string part) where T : class => (T)layout.FindName(part);

        private sealed class Proposal
        {
            public string Name { get; set; }
            public ReleaseDate? Date { get; set; }
        }

        private sealed class CategoryChoice
        {
            private readonly Guid id;
            private readonly Action<Guid, bool> changed;
            private bool selected;

            public CategoryChoice(Guid id, string name, bool selected, Action<Guid, bool> changed)
            {
                this.id = id;
                Name = name;
                this.selected = selected;
                this.changed = changed;
            }

            public string Name { get; }
            public bool Selected
            {
                get => selected;
                set
                {
                    if (selected == value) return;
                    selected = value;
                    changed(id, value);
                }
            }
        }
    }
}
