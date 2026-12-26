namespace Mixdrome.Phone.Views
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using Client.Common.Models.Navidrome;
    using Client.Common.Models.Subsonic;
    using Client.Common.Services.Navidrome;
    using Client.Common.Services;
    using Mixdrome.Phone.Common;
    using Mixdrome.Phone.Services;
    using Windows.UI.Popups;
    using Windows.UI.Xaml;
    using Windows.UI.Xaml.Controls;
    using Windows.UI.Xaml.Media;
    using Windows.UI.Xaml.Media.Imaging;
    using Windows.UI.Xaml.Navigation;
    public sealed partial class MainPage : Page
    {
        private int generation;
        private bool active;
        private bool startingPlayback;
        private PhonePlaybackObserver observer;
        private string homeAccount;
        private ScrollViewer viewport;
        private PhoneHomePanel homeTiles;
        private IList<Album> history = new List<Album>();
        private IList<Playlist> playlists = new List<Playlist>();

        public MainPage() { InitializeComponent(); NavigationCacheMode = NavigationCacheMode.Enabled; SizeChanged += OnSizeChanged; }
        protected override async void OnNavigatedTo(NavigationEventArgs args)
        {
            base.OnNavigatedTo(args); active = true; ResizeSections();
            var navigation = ++generation;
            if (!IsCurrent(navigation)) return;
            var nextObserver = new PhonePlaybackObserver(Dispatcher);
            observer = nextObserver; nextObserver.Changed += OnPlaybackChanged;
            await nextObserver.StartAsync();
            if (!IsCurrent(navigation) || !ReferenceEquals(observer, nextObserver)) { nextObserver.Dispose(); return; }
            await LoadHome();
        }
        protected override void OnNavigatedFrom(NavigationEventArgs args)
        {
            active = false; generation++;
            if (observer != null) { observer.Dispose(); observer = null; }
            base.OnNavigatedFrom(args);
        }
        private void OnPlaybackChanged(object sender, EventArgs args)
        {
            if (active && homeTiles != null && observer != null && ReferenceEquals(sender, observer)) homeTiles.SetCurrent(observer.Track, observer.Position);
        }
        private bool IsCurrent(int version) { return active && generation == version; }
        private void UpdateStatusBanner()
        {
            StatusBanner.Visibility = !string.IsNullOrEmpty(StatusText.Text) || LoadingIndicator.Visibility == Visibility.Visible
                ? Visibility.Visible : Visibility.Collapsed;
        }
        private async Task LoadHome()
        {
            var version = ++generation;
            LoadingIndicator.IsActive = true; LoadingIndicator.Visibility = Visibility.Visible; StatusText.Text = string.Empty; UpdateStatusBanner();
            try
            {
                var account = AccountIdentity.For(PhoneSettings.Load());
                if (homeAccount != account)
                {
                    homeAccount = account;
                    ArtistBackdrop.ImageSource = null;
                    history = new List<Album>();
                    if (homeTiles != null) homeTiles.SetHistory(history);
                    playlists = new List<Playlist>();
                    if (homeTiles != null) homeTiles.SetMixes(playlists);
                }
                var service = await PhoneSubsonicServiceFactory.CreateAsync();
                if (!IsCurrent(version)) return;
                if (string.IsNullOrEmpty(service.Configuration.BaseUrl)) { StatusText.Text = PhoneText.Get("ConfigureServer"); UpdateStatusBanner(); return; }
                var api = new NavidromeApi(service.Configuration);
                var albums = await api.GetAlbums(new AlbumQuery { Type = AlbumListType.Recent, Size = 3 }).ReadAsync();
                if (!IsCurrent(version)) return;
                foreach (var album in albums) album.CoverArt = service.GetCoverArtForId(album.CoverArt);
                history = albums;
                if (homeTiles != null) homeTiles.SetHistory(history);
                var mixes = (await api.GetPlaylists().ReadAsync()).OrderByDescending(p => p.Changed).ThenByDescending(p => p.Created).Take(2).ToList();
                if (!IsCurrent(version)) return;
                foreach (var mix in mixes) mix.CoverArt = service.GetCoverArtForId(mix.CoverArt);
                playlists = mixes;
                if (homeTiles != null) homeTiles.SetMixes(playlists);
                // Artist photos are supplied by the account's server, never
                // inferred from album artwork or a packaged stock portrait.
                var starred = await api.GetStarred(null).ReadAsync();
                var artistService = new WP8SubsonicService();
                artistService.Configure((Client.Common.Services.DataStructures.SubsonicService.SubsonicServiceConfiguration)service.Configuration);
                var artistIds = starred.Artists.Select(a => a.Id).Concat(albums.Select(a => a.ArtistId)).Where(id => !string.IsNullOrEmpty(id)).Distinct().Take(5);
                foreach (var id in artistIds)
                {
                    var info = await artistService.GetArtistInfoAsync(id);
                    if (!IsCurrent(version)) return;
                    Uri photo;
                    if (Uri.TryCreate(info.ImageUrl, UriKind.Absolute, out photo) && (photo.Scheme == "http" || photo.Scheme == "https"))
                    { ArtistBackdrop.ImageSource = new BitmapImage(photo); break; }
                }
            }
            catch (Exception ex) { if (IsCurrent(version)) { StatusText.Text = PhoneText.Format("LoadFailed", ex.Message); UpdateStatusBanner(); } }
            finally { if (IsCurrent(version)) { LoadingIndicator.IsActive = false; LoadingIndicator.Visibility = Visibility.Collapsed; UpdateStatusBanner(); } }
        }
        private async void OnTileClicked(object sender, PhoneTileEventArgs args)
        {
            if (args.Route == "playme") { await PlayMe(); return; }
            if (args.Route == "album" && args.Album != null) { Frame.Navigate(typeof(AlbumPage), args.Album.Id); return; }
            if (args.Route == "playlist" && args.Playlist != null) { Frame.Navigate(typeof(MixesPage), args.Playlist.Id); return; }
            Navigate(args.Route);
        }
        private async Task PlayMe()
        {
            if (startingPlayback) return;
            var version = generation; startingPlayback = true; if (homeTiles != null) homeTiles.IsBusy = true;
            try
            {
                var service = await PhoneSubsonicServiceFactory.CreateAsync();
                if (!IsCurrent(version)) return;
                if (string.IsNullOrEmpty(service.Configuration.BaseUrl)) { StatusText.Text = PhoneText.Get("ConfigureServer"); UpdateStatusBanner(); return; }
                var songs = await new NavidromeApi(service.Configuration).GetRandomSongs(new RandomSongQuery { Size = 30 }).ReadAsync();
                if (!IsCurrent(version)) return;
                if (songs.Count == 0) { StatusText.Text = PhoneText.Get("NoSongs"); UpdateStatusBanner(); return; }
                Frame.Navigate(typeof(PlaybackPage), new PlaybackNavigationParameter { IsMix = true, Playlist = songs.Select((song, index) => new SongDisplayItem { Id = song.Id, Track = index + 1, Title = song.Title ?? song.Name, Artist = song.Artist, Album = song.Album, CoverArt = song.CoverArt, Duration = song.Duration }).ToList(), StartIndex = 0 });
            }
            catch (Exception ex) { if (IsCurrent(version)) { StatusText.Text = PhoneText.Format("LoadFailed", ex.Message); UpdateStatusBanner(); } }
            finally { startingPlayback = false; if (homeTiles != null) homeTiles.IsBusy = false; }
        }
        private void Navigate(string route)
        {
            switch (route)
            {
                case "library": Frame.Navigate(typeof(LibraryPage), "artists"); break;
                case "recent": Frame.Navigate(typeof(LibraryPage), "recent"); break;
                case "mixes": Frame.Navigate(typeof(MixesPage)); break;
                case "create": Frame.Navigate(typeof(CreateMixPage)); break;
                case "offline": Frame.Navigate(typeof(OfflineMixesPage)); break;
                case "favourites": Frame.Navigate(typeof(FavouritesPage)); break;
                case "player": Frame.Navigate(typeof(PlaybackPage)); break;
            }
        }
        private void OnMenuClick(object sender, RoutedEventArgs args) { Navigate(((Button)sender).Tag as string); }
        private void OnSettingsClick(object sender, RoutedEventArgs args) { Frame.Navigate(typeof(SettingsPage)); }
        private async void OnHelpClick(object sender, RoutedEventArgs args) { await new MessageDialog(PhoneText.Get("AboutMessage"), PhoneText.Get("UiMixDrome")).ShowAsync(); }
        // Hub creates section content on demand, independently of the server requests.
        private void OnHomeLoaded(object sender, RoutedEventArgs args)
        {
            homeTiles = (PhoneHomePanel)sender;
            homeTiles.SetHistory(history);
            homeTiles.SetMixes(playlists);
            homeTiles.IsBusy = startingPlayback;
            if (observer != null) homeTiles.SetCurrent(observer.Track, observer.Position);
        }

        private void OnHomeUnloaded(object sender, RoutedEventArgs args)
        {
            if (ReferenceEquals(sender, homeTiles)) homeTiles = null;
        }

        private void OnSizeChanged(object sender, SizeChangedEventArgs args) { ResizeSections(); }
        private void ResizeSections()
        {
            if (ActualWidth <= 0) return;
            var scale = ActualWidth / 480;
            Wordmark.FontSize = 64 * scale;
            PlaySection.Width = 432 * scale;
            MenuSection.Width = 384 * scale;
        }

        // Both sections peek into the viewport at either end. SectionsInView
        // alone cannot tell which section owns the command bar on Phone 8.1.
        private void OnPanoramaLoaded(object sender, RoutedEventArgs args)
        {
            if (viewport != null) return;
            viewport = FindViewport(Panorama);
            if (viewport != null) viewport.ViewChanged += OnViewChanged;
            UpdateMenuBar();
        }

        private static ScrollViewer FindViewport(DependencyObject parent)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                var viewer = child as ScrollViewer ?? FindViewport(child);
                if (viewer != null) return viewer;
            }
            return null;
        }

        private void OnPanoramaUnloaded(object sender, RoutedEventArgs args)
        {
            if (viewport != null) viewport.ViewChanged -= OnViewChanged;
            viewport = null;
        }

        private void OnViewChanged(object sender, ScrollViewerViewChangedEventArgs args)
        {
            if (!args.IsIntermediate) UpdateMenuBar();
        }

        private void UpdateMenuBar()
        {
            // Observe the native Hub without changing its offset or snap points.
            var menuActive = MenuSection.TransformToVisual(Panorama)
                .TransformPoint(new Windows.Foundation.Point()).X < Panorama.ActualWidth / 2;
            MenuBar.Visibility = menuActive ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
