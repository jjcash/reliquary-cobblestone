using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using Playnite.SDK.Events;
using Playnite.SDK.Data;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace ReliquaryCobblestone
{
    public sealed partial class Companion : GenericPlugin
    {
        private const string ThemeId = "ReliquaryCobblestone_8ce7b719-f3f1-4213-bb81-d6dd365494c6";
        private readonly ActivityHistory history;
        private readonly GameJournal journal;
        private readonly LibraryImport imports;
        private readonly DetailsHistory detailsHistory;
        private readonly UpNextQueue upNext;
        private readonly PlaylistStore playlistStore;
        private readonly RoutineStore routines;
        private readonly LibraryMedia libraryMedia;
        private readonly HowLongToBeatEstimates estimates;
        private readonly LibraryProgressHistory progress;
        private readonly CompanionPreferenceStore preferences;
        private NoticeBoard noticeBoard;
        private PlayNextPage playNext;
        private PlaylistsPage playlists;
        private StatisticsPage statistics;
        private LibraryCheck libraryCheck;

        public override Guid Id { get; } = new Guid("d42e8910-b92a-475d-8966-c24be91c4381");
        public FilterShelf Filters { get; }
        private bool IsCobblestoneDesktop => PlayniteApi.ApplicationInfo.Mode == ApplicationMode.Desktop &&
            PlayniteApi.ApplicationSettings.DesktopTheme == ThemeId;
        private static bool HasCobblestoneStyles => Application.Current?.TryFindResource("ReliquaryBrassCombo") is Style;

        public Companion(IPlayniteAPI api) : base(api)
        {
            Properties = new GenericPluginProperties { HasSettings = false };
            Filters = new FilterShelf(api, GetPluginUserDataPath);
            history = new ActivityHistory(GetPluginUserDataPath);
            journal = new GameJournal(api, history);
            preferences = new CompanionPreferenceStore(GetPluginUserDataPath);
            progress = new LibraryProgressHistory(api, journal, GetPluginUserDataPath);
            imports = new LibraryImport(api, GetPluginUserDataPath);
            detailsHistory = new DetailsHistory(api, Filters.Reveal);
            upNext = new UpNextQueue(GetPluginUserDataPath);
            playlistStore = new PlaylistStore(GetPluginUserDataPath);
            routines = new RoutineStore(GetPluginUserDataPath);
            libraryMedia = new LibraryMedia(api, GetPluginUserDataPath);
            estimates = new HowLongToBeatEstimates(GetPluginUserDataPath);
            Filters.QuickSearchCommand = new RelayCommand(OpenQuickSearch);
            Filters.CreatePostCommand = new RelayCommand(CreateSelectedPost);
            Filters.CreateCollageCommand = new RelayCommand(() => OpenCollage(PlayniteApi.MainView.SelectedGames));
            Filters.CreateFavoritesCommand = new RelayCommand(() => OpenPost(null, PostTemplate.Favorites));
            Filters.CreateRecapCommand = new RelayCommand(CreateRecentRecap);
            AddCustomElementSupport(new AddCustomElementSupportArgs
            {
                SourceName = "ReliquaryCobblestone",
                ElementList = new List<string> { "Journal", "JournalNote", "JournalSession", "DetailsHistory", "LaunchOptions", "References", "Routines", "GameActivityPanel" }
            });
            AddSettingsSupport(new AddSettingsSupportArgs
            {
                SourceName = "ReliquaryCobblestone",
                SettingsRoot = nameof(Filters)
            });
            AddConvertersSupport(new AddConvertersSupportArgs
            {
                SourceName = "ReliquaryCobblestone",
                Converters = new List<IValueConverter>
                {
                    new SteamLinksConverter(),
                    new ReferenceLinksConverter(),
                    new TrophyShelfConverter(),
                    new AchievementArtConverter()
                }
            });
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            preferences.Load();
            journal.Start(preferences.Current.CompletionStatuses ?? ReadJournalSettings());
            if (IsCobblestoneDesktop)
            {
                PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                {
                    if (!HasCobblestoneStyles) return;
                    imports.Start();
                    progress.Start();
                    Filters.Start();
                    detailsHistory.Start();
                    BindQuickSearch();
                    ScreenshotsAppearance.Register(PlayniteApi);
                    SidebarAppearance.Register();
                });
            }
        }

        public override IEnumerable<SidebarItem> GetSidebarItems()
        {
            if (IsCobblestoneDesktop && HasCobblestoneStyles)
            {
                yield return new SidebarItem
                {
                    Title = "Notice Board",
                    Type = SiderbarItemType.View,
                    Icon = "ReliquaryNoticeBoardIcon",
                    Opened = OpenNoticeBoard,
                    Closed = () => noticeBoard?.Close()
                };
                if (Application.Current.TryFindResource("ReliquaryPlayNextIcon") != null)
                {
                    yield return new SidebarItem
                    {
                        Title = "Play Next",
                        Type = SiderbarItemType.View,
                        Icon = "ReliquaryPlayNextIcon",
                        Opened = OpenPlayNext,
                        Closed = () => playNext?.Close()
                    };
                }
                if (Application.Current.TryFindResource("ReliquaryStatisticsIcon") != null)
                {
                    yield return new SidebarItem
                    {
                        Title = "Cobblestone Statistics",
                        Type = SiderbarItemType.View,
                        Icon = "ReliquaryStatisticsIcon",
                        Opened = OpenStatistics,
                        Closed = () => statistics?.Close()
                    };
                }
                if (HasPlaylistsStyle)
                {
                    yield return new SidebarItem
                    {
                        Title = "Playlists",
                        Type = SiderbarItemType.View,
                        Icon = "ReliquaryPlaylistsIcon",
                        Opened = OpenPlaylists,
                        Closed = () => playlists?.Close()
                    };
                }
                yield return new SidebarItem
                {
                    Title = "Library Check",
                    Type = SiderbarItemType.View,
                    Icon = "ReliquaryLibraryCheckIcon",
                    Opened = OpenLibraryCheck,
                    Closed = () => libraryCheck?.Close()
                };
            }
        }

        private System.Windows.Controls.Control OpenNoticeBoard()
        {
            if (noticeBoard == null)
            {
                noticeBoard = new NoticeBoard(PlayniteApi, Filters.Reveal, journal, upNext, playlistStore, routines, estimates,
                    preferences, OpenCompanionSettings, game => OpenPost(game, PostTemplate.Completion));
            }

            noticeBoard.Open();
            return noticeBoard;
        }

        private Control OpenPlayNext()
        {
            if (playNext == null) playNext = new PlayNextPage(PlayniteApi, upNext, Filters.Reveal, estimates);
            playNext.Open();
            return playNext;
        }

        private Control OpenStatistics()
        {
            if (statistics == null)
                statistics = new StatisticsPage(PlayniteApi, history, Filters.Reveal,
                    (period, recap) => OpenPost(null, PostTemplate.Recap, recap: recap, period: period),
                    estimates, progress)
                    { SessionChanged = journal.Announce };
            statistics.Open();
            return statistics;
        }

        public override void OnGameStarted(OnGameStartedEventArgs args) => history.Start(args.Game);

        public override void OnGameSelected(OnGameSelectedEventArgs args) => detailsHistory.Observe(args.NewValue);

        private Control OpenLibraryCheck()
        {
            if (libraryCheck == null)
            {
                libraryCheck = new LibraryCheck(PlayniteApi, Filters.Reveal, GetPluginUserDataPath, imports, libraryMedia);
            }
            libraryCheck.Open();
            return libraryCheck;
        }

        public override void OnGameStopped(OnGameStoppedEventArgs args)
        {
            history.Stop(args.Game, args.ElapsedSeconds);
            journal.Announce(args.Game.Id);
            statistics?.ActivityChanged();
        }

        public override void OnGameInstalled(OnGameInstalledEventArgs args) => RecordInstallChange(args.Game, true);

        public override void OnGameUninstalled(OnGameUninstalledEventArgs args) => RecordInstallChange(args.Game, false);

        private void RecordInstallChange(Game game, bool installed)
        {
            if (history.InstallChanged(game, installed)) statistics?.InstallHistoryChanged();
        }

        public override void OnLibraryUpdated(OnLibraryUpdatedEventArgs args)
        {
            if (imports.Complete()) libraryCheck?.ImportCompleted();
        }

        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
            UnbindQuickSearch();
            noticeBoard?.Dispose();
            playNext?.Dispose();
            playlists?.Dispose();
            statistics?.Close();
            libraryCheck?.Dispose();
            imports.Dispose();
            progress.Stop();
            detailsHistory.Stop();
            Filters.Stop();
            journal.Stop();
        }

        public override Control GetGameViewControl(GetGameViewControlArgs args)
        {
            if (args.Mode != ApplicationMode.Desktop) return null;
            switch (args.Name)
            {
                case "Journal": return new GameJournalControl(journal);
                case "JournalNote": return new GameJournalNote(journal);
                case "JournalSession": return new GameJournalSession(journal);
                case "DetailsHistory": return new DetailsHistoryControl(detailsHistory);
                case "LaunchOptions": return new LaunchOptions(PlayniteApi);
                case "References": return new GameReferences(PlayniteApi, GetPluginUserDataPath);
                case "Routines": return new GameRoutines(PlayniteApi, routines);
                case "GameActivityPanel": return new GameActivityPanel(journal, history);
                default: return null;
            }
        }

        public override IEnumerable<GameMenuItem> GetGameMenuItems(GetGameMenuItemsArgs args)
        {
            if (args.Games?.Count == 1)
            {
                yield return new GameMenuItem
                {
                    Description = "Create Post",
                    Action = action => OpenGamePost(action.Games?.SingleOrDefault())
                };
                if (IsCobblestoneDesktop && !args.Games[0].Hidden)
                {
                    var gameId = args.Games[0].Id;
                    var queued = IsInUpNext(gameId);
                    yield return new GameMenuItem
                    {
                        Description = queued ? "Remove from Up Next" : "Add to Up Next",
                        Action = _ => PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                        {
                            var game = PlayniteApi.Database.Games[gameId];
                            if (game == null || game.Hidden) return;
                            var error = queued ? upNext.Remove(gameId) : upNext.Add(gameId);
                            if (error != null) PlayniteApi.Dialogs.ShowMessage(error);
                        })
                    };
                }
            }
            if (IsCobblestoneDesktop && HasCobblestoneStyles && args.Games?.Any(game => !game.Hidden) == true)
            {
                yield return new GameMenuItem
                {
                    Description = "Create Game Collage",
                    Action = action => OpenCollage(action.Games)
                };
                if (HasPlaylistsStyle)
                {
                    yield return new GameMenuItem
                    {
                        Description = "Add to Playlist…",
                        Action = action => OpenPlaylistsWindow(action.Games?.Where(game => !game.Hidden).Select(game => game.Id).Distinct().ToArray())
                    };
                }
            }
        }

        private void CreateSelectedPost()
        {
            var selection = PlayniteApi.MainView.SelectedGames?.Take(2).ToArray();
            if (selection?.Length != 1 || selection[0].Hidden)
            {
                PlayniteApi.Dialogs.ShowMessage("Select one visible game to create a rating or completion post.");
                return;
            }
            OpenGamePost(selection[0]);
        }

        private void OpenGamePost(Game game)
        {
            if (game == null) return;
            var completion = journal.Tracks(game.CompletionStatusId) || journal.CompletionFor(game) != null;
            OpenPost(game, completion ? PostTemplate.Completion : PostTemplate.Rating);
        }

        private void OpenCollage(IEnumerable<Game> games)
        {
            var ids = games?.Where(game => !game.Hidden).Select(game => game.Id).Distinct().ToArray();
            if (ids?.Length > 0) OpenPost(null, PostTemplate.Collage, ids);
            else PlayniteApi.Dialogs.ShowMessage("Select at least one visible game to create a collage.");
        }

        private void CreateRecentRecap()
        {
            var sessions = history.ReadSessions();
            if (sessions == null)
            {
                PlayniteApi.Dialogs.ShowMessage("The Companion couldn’t read its local session history.");
                return;
            }
            var completions = history.RecentCompletions();
            var anchor = DateTime.Today;
            var weekStart = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
            var zone = TimeZoneInfo.Local;
            OpenPost(null, PostTemplate.Recap, recap: period => new PostRecap(period,
                ActivityStatistics.Calculate(sessions, period, anchor, anchor, weekStart, zone),
                completions, zone, id => PlayniteApi.Database.Games[id]));
        }

        private bool IsInUpNext(Guid id)
        {
            try { return upNext.Read().Contains(id); }
            catch (Exception error) when (error is InvalidDataException || error is IOException || error is UnauthorizedAccessException)
            {
                return false;
            }
        }

        public override IEnumerable<MainMenuItem> GetMainMenuItems(GetMainMenuItemsArgs args)
        {
            if (IsCobblestoneDesktop && HasCobblestoneStyles)
                yield return new MainMenuItem
                {
                    Description = "Quick Search", MenuSection = "@Cobblestone", Action = _ => OpenQuickSearch()
                };
            yield return new MainMenuItem
            {
                Description = "Create Favorite Games Post", MenuSection = "@Cobblestone",
                Action = _ => OpenPost(null, PostTemplate.Favorites)
            };
            if (IsCobblestoneDesktop && HasCobblestoneStyles) yield return new MainMenuItem
            {
                Description = "Companion Settings", MenuSection = "@Cobblestone", Action = _ => OpenCompanionSettings()
            };
            if (PlayniteApi.ApplicationInfo.Mode == ApplicationMode.Desktop) yield return new MainMenuItem
            {
                Description = "Backup and Diagnostics", MenuSection = "@Cobblestone", Action = _ => OpenBackupDiagnostics()
            };
        }

        private void OpenPost(Game game, PostTemplate type, Guid[] selection = null,
            Func<StatisticsPeriod, PostRecap> recap = null, StatisticsPeriod period = StatisticsPeriod.Week)
        {
            PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                new PostComposer(PlayniteApi, journal, game, type, PlayniteApi.Dialogs.GetCurrentAppWindow(), selection, recap, period).Show());
        }

        private Guid[] ReadJournalSettings()
        {
            try
            {
                var path = Path.Combine(GetPluginUserDataPath(), "journal.json");
                if (!File.Exists(path)) return null;
                if (Serialization.TryFromJsonFile<JournalSettings>(path, out var settings))
                {
                    return settings?.CompletionStatuses ?? Array.Empty<Guid>();
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                LogManager.GetLogger().Error(error, "Could not read Cobblestone completion tracking settings.");
            }

            return Array.Empty<Guid>();
        }

    }

    public sealed class SteamLinksConverter : IValueConverter
    {
        private readonly bool excludeReferences;
        private readonly ConditionalWeakTable<IList, ListCollectionView> directViews =
            new ConditionalWeakTable<IList, ListCollectionView>();
        private readonly ConditionalWeakTable<IList, ListCollectionView> menuViews =
            new ConditionalWeakTable<IList, ListCollectionView>();

        public SteamLinksConverter() : this(false) { }

        internal SteamLinksConverter(bool excludeReferences) => this.excludeReferences = excludeReferences;

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var menu = string.Equals(parameter as string, "Menu", StringComparison.Ordinal);
            bool ShowLink(Link link) => IsSteamCommunityLink(link.Url) == menu &&
                (!excludeReferences || ReferenceLink.Classify(link) == ReferenceKind.None);
            var links = value as IList;
            if (links == null)
            {
                return (value as IEnumerable)?.OfType<Link>().Where(ShowLink).ToArray() ?? Array.Empty<Link>();
            }

            return (menu ? menuViews : directViews).GetValue(links, source =>
            {
                var view = new ListCollectionView(source)
                {
                    Filter = item => item is Link link && ShowLink(link)
                };
                view.LiveFilteringProperties.Add(nameof(Link.Url));
                if (excludeReferences) view.LiveFilteringProperties.Add(nameof(Link.Name));
                view.IsLiveFiltering = true;
                return view;
            });
        }

        internal static bool IsSteamCommunityLink(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) ||
                (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                return false;
            }

            var host = uri.IdnHost;
            var path = uri.AbsolutePath.Trim('/').Split('/');
            if (host == "store.steampowered.com" || host == "www.store.steampowered.com")
            {
                if (!path[0].Equals("news", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                return (path.Length >= 3 && path[1].Equals("app", StringComparison.OrdinalIgnoreCase)) ||
                    uri.Query.TrimStart('?').Split('&').Any(query =>
                        query.StartsWith("appids=", StringComparison.OrdinalIgnoreCase) ||
                        query.StartsWith("appid=", StringComparison.OrdinalIgnoreCase));
            }

            if (host != "steamcommunity.com" && host != "www.steamcommunity.com")
            {
                return false;
            }

            if (path.Length < 2 || !uint.TryParse(path[1], NumberStyles.None, CultureInfo.InvariantCulture, out _))
            {
                return false;
            }

            if (path[0].Equals("stats", StringComparison.OrdinalIgnoreCase))
            {
                return path.Length >= 3 && path[2].Equals("achievements", StringComparison.OrdinalIgnoreCase);
            }

            if (path[0].Equals("games", StringComparison.OrdinalIgnoreCase))
            {
                return path.Length == 2 || path[2].Equals("announcements", StringComparison.OrdinalIgnoreCase);
            }

            if (!path[0].Equals("app", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (path.Length == 2)
            {
                return true;
            }

            switch (path[2].ToLowerInvariant())
            {
                case "discussions":
                case "guides":
                case "news":
                case "workshop":
                case "announcements":
                case "allnews":
                case "achievements":
                    return true;
                default:
                    return false;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }

    public sealed class ReferenceLinksConverter : IValueConverter
    {
        private readonly SteamLinksConverter converter = new SteamLinksConverter(true);

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            converter.Convert(value, targetType, parameter, culture);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
    }

    public sealed class TrophyShelfConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            // The add-on owns the model. Read its public theme fields without loading its DLL.
            var list = (value as IEnumerable)?.Cast<object>().ToList();
            if (list == null || list.Count == 0)
            {
                return Array.Empty<object>();
            }

            var type = list[0].GetType();
            var unlocked = type.GetProperty("Unlocked");
            var unlockTime = type.GetProperty("UnlockTimeUtc");
            if (unlocked == null)
            {
                return DependencyProperty.UnsetValue;
            }

            var trophies = list.Where(item => Equals(unlocked.GetValue(item), true))
                .OrderByDescending(item => unlockTime?.GetValue(item) as DateTime?)
                .Take(5).ToArray();
            return trophies.Length == 0 ? list.Take(5).ToArray() : trophies;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }
}
