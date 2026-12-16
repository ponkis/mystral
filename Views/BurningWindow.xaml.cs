using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Mystral.Configuration;
using Mystral.Controls;
using Mystral.Models;
using Mystral.Services;
using static Mystral.Services.ArtworkTint;

namespace Mystral.Views;

public partial class BurningWindow : GlassToolWindow
{
    private BurnTrackDraft _draft;
    private readonly AudioTagService _audioTagService;
    private readonly ImageArtworkLoader _artworkLoader;
    private readonly GlobeConnectionService _globeConnectionService;
    private readonly MusicBrainzService _musicBrainzService = new();
    private readonly LyricsService _lyricsService = new();
    private readonly BurnHelpService _burnHelpService = new();
    private readonly BitmapSource _placeholderArtwork;
    private readonly BitmapSource _defaultDiscArtwork;
    private CancellationTokenSource? _operationCts;
    private BurnEditorState _baselineState;
    private string? _coverArtworkHash;
    private string? _discArtworkHash;
    private bool _isInitialized;
    private bool _hasUnsavedChanges;
    private bool _isBusy;
    private bool _isSaving;
    private bool _isClosingConfirmed;
    private bool _isDiscUploadTilePointerDown;
    private BitmapSource? _lastArtworkTintSource;

    public BurningWindow(
        BurnTrackDraft draft,
        AudioTagService audioTagService,
        ImageArtworkLoader artworkLoader,
        AppSettingsService settingsService,
        GlobeConnectionService globeConnectionService)
        : base(settingsService)
    {
        _draft = draft;
        _audioTagService = audioTagService;
        _artworkLoader = artworkLoader;
        _globeConnectionService = globeConnectionService;
        _placeholderArtwork = artworkLoader.LoadApplicationImage("unknown.png");
        _defaultDiscArtwork = artworkLoader.LoadApplicationImage("cd_default_cover.png");

        InitializeComponent();
        InitializeGlassPresentation(RootCard, WindowScale);
        LoadDraftIntoEditor(draft);
    }

    internal event EventHandler? PresentationChanged;

    internal event EventHandler? TrackReplaced;

    internal event EventHandler? BurnCompleted;

    internal event EventHandler? CloseRequestCanceled;

    internal string PresentationTitle => TitleBox.Text.Trim();

    internal string PresentationArtist => ArtistBox.Text.Trim();

    internal BitmapSource? PresentationCover => _draft.CoverArtwork?.Preview;

    internal BitmapSource PresentationDisc => _draft.DiscArtwork?.Preview ?? _defaultDiscArtwork;

    internal void HideForDiscRemoval() => PlayAnimatedHide();

    internal void ShowAfterDiscInsertion() => PlayAnimatedShow();

    protected override void OnGlassAppearanceChanged(bool immediate)
    {
        ApplyArtworkTint(_lastArtworkTintSource, immediate);
    }

    protected override async Task OnGlassWindowLoadedAsync()
    {
        await RefreshArtworkUiAsync();
        if (!IsClosed && !IsClosingOrClosed)
        {
            _burnHelpService.TryShowFirstTimeWelcome(SettingsService);
        }
    }

    protected override async Task<bool> ConfirmCloseAsync()
    {
        if (_isBusy)
        {
            CloseRequestCanceled?.Invoke(this, EventArgs.Empty);
            return false;
        }

        if (!_isClosingConfirmed && _hasUnsavedChanges)
        {
            var result = AppDialogWindow.ShowQuestion(
                this,
                "Unsaved changes",
                "Save your CD metadata before closing?");
            if (result == MessageBoxResult.Cancel)
            {
                CloseRequestCanceled?.Invoke(this, EventArgs.Empty);
                return false;
            }

            if (result == MessageBoxResult.No)
            {
                _isClosingConfirmed = true;
            }
            else
            {
                if (!await SaveBurnedFileAsync())
                {
                    CloseRequestCanceled?.Invoke(this, EventArgs.Empty);
                    return false;
                }

                _isClosingConfirmed = true;
            }
        }

        return true;
    }

    protected override void OnGlassWindowClosed()
    {
        _operationCts?.Cancel();
        _operationCts?.Dispose();
        _operationCts = null;
        _musicBrainzService.Dispose();
        _lyricsService.Dispose();
        Mouse.OverrideCursor = null;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isSaving)
        {
            Close();
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F1)
        {
            e.Handled = true;
            OpenBurnGuide();
        }
    }

    private void OpenBurnGuide()
    {
        if (!_burnHelpService.TryOpenGuide())
        {
            AppDialogWindow.ShowWarning(
                this,
                "Burn guide unavailable",
                "Mystral couldn't open the Burn Mode help guide.");
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isSaving)
        {
            Close();
        }
    }

    private void MetadataBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isInitialized)
        {
            return;
        }

        UpdatePreviewText();
        UpdateDirtyState();
        PresentationChanged?.Invoke(this, EventArgs.Empty);
    }

    private void LyricsBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitialized)
        {
            UpdateDirtyState();
        }
    }

    private void NumericTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = e.Text.Any(character => character is < '0' or > '9');
    }

    private void NumericTextBox_Pasting(object sender, DataObjectPastingEventArgs e)
    {
        if (sender is not TextBox textBox
            || !e.DataObject.GetDataPresent(DataFormats.UnicodeText)
            || e.DataObject.GetData(DataFormats.UnicodeText) is not string pastedText
            || pastedText.Any(character => character is < '0' or > '9'))
        {
            e.CancelCommand();
            return;
        }

        var proposedLength = textBox.Text.Length - textBox.SelectionLength + pastedText.Length;
        if (proposedLength > textBox.MaxLength)
        {
            e.CancelCommand();
        }
    }

    private async void JewelPreview_UploadCoverRequested(object? sender, EventArgs e)
    {
        await UploadArtworkAsync(isDiscArtwork: false);
    }

    private async void CoverUploadButton_Click(object sender, RoutedEventArgs e)
    {
        await UploadArtworkAsync(isDiscArtwork: false);
    }

    private async void DiscArtworkPreview_UploadArtworkRequested(object? sender, EventArgs e)
    {
        await UploadArtworkAsync(isDiscArtwork: true);
    }

    private void DiscUploadTile_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled
            || e.LeftButton != MouseButtonState.Pressed
            || !Mouse.Capture(DiscUploadTile, CaptureMode.Element))
        {
            return;
        }

        _isDiscUploadTilePointerDown = true;
        e.Handled = true;
    }

    private async void DiscUploadTile_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled || !_isDiscUploadTilePointerDown)
        {
            return;
        }

        _isDiscUploadTilePointerDown = false;
        var shouldUpload = DiscUploadTile.IsMouseOver;
        if (DiscUploadTile.IsMouseCaptured)
        {
            Mouse.Capture(null);
        }

        e.Handled = true;
        if (shouldUpload)
        {
            await UploadArtworkAsync(isDiscArtwork: true);
        }
    }

    private void DiscUploadTile_LostMouseCapture(object sender, MouseEventArgs e)
    {
        _isDiscUploadTilePointerDown = false;
    }

    private void ArtworkButton_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not FrameworkElement { ContextMenu.Items.Count: > 0 } element
            || element.ContextMenu.Items[0] is not MenuItem deleteItem)
        {
            return;
        }

        deleteItem.IsEnabled = string.Equals(element.Tag as string, "Disc", StringComparison.Ordinal)
            ? _draft.DiscArtwork is not null
            : _draft.CoverArtwork is not null;
    }

    private async void DeleteCoverArtwork_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _draft.CoverArtwork is null)
        {
            return;
        }

        _draft.CoverArtwork = null;
        _coverArtworkHash = null;
        UpdateDirtyState();
        await RefreshArtworkUiAsync();
    }

    private async void DeleteDiscArtwork_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _draft.DiscArtwork is null)
        {
            return;
        }

        _draft.DiscArtwork = null;
        _discArtworkHash = null;
        UpdateDirtyState();
        await RefreshArtworkUiAsync();
    }

    private void SaveDiscArtworkGuide_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Save CD artwork guide",
            AddExtension = true,
            DefaultExt = ".png",
            FileName = "cd-artwork-guide.png",
            Filter = "PNG image|*.png"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var guidePath = Path.Combine(
                AppContext.BaseDirectory,
                "Resources",
                "Images",
                "cd_mask.png");
            File.Copy(guidePath, dialog.FileName, overwrite: true);
            AppDialogWindow.ShowConfirmationWithIcon(
                this,
                "Guide saved",
                "The CD artwork guide was saved. Align your artwork to its transparent area for a perfect disc print.",
                "Resources/save.ico");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            AppDialogWindow.ShowWarning(this, "Could not save the guide", ex.Message);
        }
    }

    private async Task UploadArtworkAsync(bool isDiscArtwork)
    {
        if (_isBusy)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = isDiscArtwork ? "Choose CD artwork" : "Choose cover artwork",
            CheckFileExists = true,
            Multiselect = false,
            Filter = "Image files|*.png;*.jpg;*.jpeg;*.jfif;*.bmp;*.gif;*.tif;*.tiff;*.webp|All files|*.*"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        BeginOperation();
        var cancellationToken = _operationCts!.Token;
        SetBusy(true);
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            var artwork = await _artworkLoader.LoadFileAsync(dialog.FileName, cancellationToken);
            if (isDiscArtwork)
            {
                _draft.DiscArtwork = artwork;
                _discArtworkHash = HashArtwork(artwork);
            }
            else
            {
                _draft.CoverArtwork = artwork;
                _coverArtworkHash = HashArtwork(artwork);
            }

            UpdateDirtyState();
            await RefreshArtworkUiAsync();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            AppDialogWindow.ShowWarning(this, "Unsupported image", ex.Message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            Mouse.OverrideCursor = null;
            EndOperation();
            if (!IsClosed)
            {
                SetBusy(false);
            }
        }
    }

    private async void ReplaceSongButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        if (_hasUnsavedChanges)
        {
            var result = AppDialogWindow.ShowQuestion(
                this,
                "Unsaved changes",
                "Save your CD metadata before replacing the song?");
            if (result == MessageBoxResult.Cancel)
            {
                return;
            }

            if (result == MessageBoxResult.Yes && !await SaveBurnedFileAsync())
            {
                return;
            }
        }

        var dialog = new OpenFileDialog
        {
            Title = "Choose an audio file to burn to a CD",
            CheckFileExists = true,
            Multiselect = false,
            Filter = "Audio files|*.mp3;*.mp2;*.mp1;*.flac;*.m4a;*.m4b;*.aac;*.ogg;*.oga;*.opus;*.wav;*.aif;*.aiff;*.wma;*.asf;*.ape;*.wv;*.mpc;*.mpp;*.webm;*.dsf;*.aa;*.aax|All files|*.*"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        BeginOperation();
        var cancellationToken = _operationCts!.Token;
        SetBusy(true);
        Mouse.OverrideCursor = Cursors.Wait;
        BurnTrackDraft? replacement = null;
        try
        {
            replacement = await _audioTagService.ReadAsync(dialog.FileName, cancellationToken);
        }
        catch (Exception ex) when (ex is InvalidDataException
                                   or IOException
                                   or UnauthorizedAccessException
                                   or NotSupportedException)
        {
            AppDialogWindow.ShowWarning(
                this,
                "Unsupported audio file",
                "The selected file is not a supported audio file.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            Mouse.OverrideCursor = null;
            EndOperation();
            if (!IsClosed)
            {
                SetBusy(false);
            }
        }

        if (replacement is null || IsClosed)
        {
            return;
        }

        LoadDraftIntoEditor(replacement);
        await RefreshArtworkUiAsync();
        TrackReplaced?.Invoke(this, EventArgs.Empty);
    }

    private async void FetchButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        SyncDraftFromForm();
        var lookupQuery = MusicBrainzTrackQuery.FromDraft(_draft);
        if (!MusicBrainzService.HasSufficientLookupCriteria(lookupQuery))
        {
            AppDialogWindow.ShowWarning(
                this,
                "More details needed",
                "Enter a song title, or combine identifying details such as artist, album, and track number, before fetching song data and lyrics.");
            TitleBox.Focus();
            return;
        }

        var lookupTitle = _draft.Title;
        var lookupArtist = _draft.Artist;
        var lookupAlbum = _draft.Album;
        var lyricsProvider = SettingsService.Settings.Behavior.BurnLyricsProvider;
        var (useMusicBrainzRefinement, targetLyricsProvider, providerLabel) = ResolveBurnLyricsStrategy(lyricsProvider);

        BeginOperation();
        var cancellationToken = _operationCts!.Token;
        // A lost connection can stall each request until its own timeout and
        // retries stack up, so the whole fetch gets one overall deadline.
        using var fetchDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        fetchDeadline.CancelAfter(TimeSpan.FromSeconds(90));
        var fetchToken = fetchDeadline.Token;
        SetBusy(true);
        MusicBrainzTrackData? result = null;
        LyricsResult? lyricsResult = null;
        ArtworkAsset? fetchedCover = null;
        ArtworkAsset? fetchedDisc = null;
        Exception? metadataError = null;
        Exception? lyricsError = null;
        var wasCanceled = false;
        var progressWindow = new OperationProgressWindow(
            this,
            "Fetch song data",
            "Fetching song data",
            "Searching for a matching song…",
            isIndeterminate: true,
            _operationCts.Cancel,
            iconPath: "Resources/search.ico",
            progressBrush: Brushes.LightSeaGreen);
        progressWindow.ContentRendered += async (_, _) =>
        {
            Task<LyricsResult>? directLyricsTask = !useMusicBrainzRefinement
                && !string.IsNullOrWhiteSpace(lookupTitle)
                ? _lyricsService.GetLyricsAsync(
                    lookupTitle,
                    lookupArtist,
                    lookupAlbum,
                    _draft.Duration,
                    targetLyricsProvider,
                    fetchToken)
                : null;
            try
            {
                result = await _musicBrainzService.FetchTrackDataAsync(
                    lookupQuery,
                    fetchToken);
                if (result?.CoverArtwork is { Length: > 0 } coverBytes)
                {
                    fetchedCover = await TryLoadFetchedArtworkAsync(coverBytes, fetchToken);
                }

                if (result?.DiscArtwork is { Length: > 0 } discBytes)
                {
                    fetchedDisc = await TryLoadFetchedArtworkAsync(discBytes, fetchToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                wasCanceled = true;
            }
            catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
            {
                wasCanceled = true;
            }
            catch (Exception ex)
            {
                metadataError = CreateFetchConnectionError("MusicBrainz", ex);
            }

            try
            {
                if (directLyricsTask is not null)
                {
                    lyricsResult = await directLyricsTask;
                }
                else if (!fetchToken.IsCancellationRequested)
                {
                    var lyricsTitle = useMusicBrainzRefinement
                        ? PreferFetched(result?.Title, lookupTitle)
                        : PreferFetched(lookupTitle, result?.Title ?? string.Empty);
                    if (!string.IsNullOrWhiteSpace(lyricsTitle))
                    {
                        var lyricsArtist = useMusicBrainzRefinement
                            ? PreferFetched(result?.Artist, lookupArtist)
                            : PreferFetched(lookupArtist, result?.Artist ?? string.Empty);
                        var lyricsAlbum = useMusicBrainzRefinement
                            ? PreferFetched(result?.Album, lookupAlbum)
                            : PreferFetched(lookupAlbum, result?.Album ?? string.Empty);
                        lyricsResult = await _lyricsService.GetLyricsAsync(
                            lyricsTitle,
                            lyricsArtist,
                            lyricsAlbum,
                            _draft.Duration,
                            targetLyricsProvider,
                            fetchToken);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                wasCanceled = true;
            }
            catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
            {
                wasCanceled = true;
            }
            catch (Exception ex)
            {
                lyricsError = CreateFetchConnectionError(providerLabel, ex);
            }
            finally
            {
                progressWindow.CloseOperationWindow();
            }
        };

        try
        {
            progressWindow.ShowDialog();
            metadataError ??= progressWindow.CancellationError;
            if (wasCanceled)
            {
                return;
            }

            var metadataApplied = result is not null;
            if (result is not null)
            {
                ApplyFetchedText(result);
                if (fetchedCover is not null)
                {
                    _draft.CoverArtwork = fetchedCover;
                    _coverArtworkHash = HashArtwork(fetchedCover);
                }

                if (fetchedDisc is not null)
                {
                    _draft.DiscArtwork = fetchedDisc;
                    _discArtworkHash = HashArtwork(fetchedDisc);
                }
            }

            var lyricsApplied = ApplyFetchedLyrics(lyricsResult);
            if (!metadataApplied && !lyricsApplied)
            {
                ShowFetchNotFound(metadataError, lyricsError, lyricsResult, providerLabel);
                return;
            }

            UpdateDirtyState();
            await RefreshArtworkUiAsync();
            var matchedLyricsSource = string.IsNullOrWhiteSpace(lyricsResult?.TrackInfo?.SourceName)
                ? providerLabel
                : lyricsResult.TrackInfo.SourceName;
            var confirmationMessage = (metadataApplied, lyricsApplied) switch
            {
                (true, true) => $"Song data was fetched from MusicBrainz and lyrics were fetched from {matchedLyricsSource}.",
                (true, false) when lyricsResult?.Status == LyricsStatus.Instrumental =>
                    $"Song data was fetched from MusicBrainz. {matchedLyricsSource} marks this track as instrumental.",
                (true, false) => $"Song data was fetched from MusicBrainz. {providerLabel} did not return lyrics.",
                _ => $"Lyrics were fetched from {matchedLyricsSource}. MusicBrainz did not return a confident metadata match."
            };
            if (lyricsResult?.Status == LyricsStatus.Instrumental)
            {
                AppDialogWindow.ShowConfirmationWithIcon(
                    this,
                    "Fetch complete",
                    confirmationMessage,
                    "Resources/instrumental.ico");
            }
            else
            {
                AppDialogWindow.ShowConfirmation(this, "Fetch complete", confirmationMessage);
            }

            if (metadataError is not null)
            {
                AppDialogWindow.ShowWarning(
                    this,
                    "MusicBrainz fetch incomplete",
                    metadataError.Message);
            }

            if (lyricsError is not null)
            {
                AppDialogWindow.ShowWarning(
                    this,
                    "Could not fetch lyrics",
                    lyricsError.Message);
            }

            // Warn when no cover ended up on the draft, distinguishing a temporary
            // download failure from artwork that genuinely does not exist — mirroring
            // the CD-artwork messaging below.
            if (result is not null && _draft.CoverArtwork is null)
            {
                if (result.CoverOutcome == ArtworkFetchOutcome.Failed)
                {
                    AppDialogWindow.ShowWarning(
                        this,
                        "Cover art not downloaded",
                        "The cover art couldn't be downloaded right now (a temporary Cover Art Archive issue). Try fetching again, or add cover art yourself from the Artwork tab.");
                }
                else
                {
                    AppDialogWindow.ShowWarningWithIcon(
                        this,
                        "Cover art not found",
                        "Cover Art Archive has no cover art for this release. You can add cover art yourself from the Artwork tab.",
                        "Resources/artwork.ico");
                }
            }

            if (result is not null && fetchedDisc is null && _draft.DiscArtwork is null)
            {
                if (result.DiscOutcome == ArtworkFetchOutcome.Failed)
                {
                    AppDialogWindow.ShowWarning(
                        this,
                        "CD artwork not downloaded",
                        "The disc artwork couldn't be downloaded right now (a temporary Cover Art Archive issue). Try fetching again; it is optional.");
                }
                else
                {
                    AppDialogWindow.ShowWarningWithIcon(
                        this,
                        "CD artwork not found",
                        "MusicBrainz has no disc or medium artwork for this release. You can upload CD artwork yourself from the Artwork tab; it is optional.",
                        "Resources/artwork.ico");
                }
            }
        }
        finally
        {
            EndOperation();
            if (!IsClosed)
            {
                SetBusy(false);
            }
        }
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (await SaveBurnedFileAsync())
        {
            _isClosingConfirmed = true;
            Close();
        }
    }

    private async Task<bool> SaveBurnedFileAsync(bool showSuccess = true)
    {
        if (_isBusy)
        {
            return false;
        }

        SyncDraftFromForm();
        try
        {
            AudioTagService.ValidateDraft(_draft);
        }
        catch (InvalidDataException ex)
        {
            AppDialogWindow.ShowWarning(this, "Check the metadata", ex.Message);
            return false;
        }

        var sourceExtension = Path.GetExtension(_draft.SourcePath);
        var dialog = new SaveFileDialog
        {
            Title = "Save burned audio file",
            AddExtension = true,
            OverwritePrompt = true,
            DefaultExt = sourceExtension,
            FileName = AudioTagService.CreateSuggestedOutputFileName(_draft),
            Filter = sourceExtension.Length == 0
                ? "All files|*.*"
                : $"Original audio format (*{sourceExtension})|*{sourceExtension}"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return false;
        }

        if (!string.Equals(Path.GetExtension(dialog.FileName), sourceExtension, StringComparison.OrdinalIgnoreCase))
        {
            AppDialogWindow.ShowWarning(
                this,
                "Keep the original format",
                sourceExtension.Length == 0
                    ? "Metadata burning does not transcode audio. Keep the original file name format."
                    : $"Metadata burning does not transcode audio. Save the copy as a {sourceExtension} file.");
            return false;
        }

        if (string.Equals(
                Path.GetFullPath(dialog.FileName),
                Path.GetFullPath(_draft.SourcePath),
                StringComparison.OrdinalIgnoreCase))
        {
            AppDialogWindow.ShowWarning(
                this,
                "Choose another location",
                "Choose a different folder or file name so the original audio is preserved.");
            return false;
        }

        BeginOperation();
        var cancellationToken = _operationCts!.Token;
        _isSaving = true;
        SetBusy(true);
        Exception? operationError = null;
        var wasCanceled = false;
        var progressWindow = new OperationProgressWindow(
            this,
            "Burning CD",
            "Burning your CD",
            "Copying the audio and writing its metadata…",
            isIndeterminate: false,
            _operationCts.Cancel);
        progressWindow.ContentRendered += async (_, _) =>
        {
            var progress = new Progress<double>(value => progressWindow.SetProgress(value));
            try
            {
                await _audioTagService.SaveCopyAsync(
                    _draft,
                    dialog.FileName,
                    progress,
                    cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                wasCanceled = true;
            }
            catch (Exception ex)
            {
                operationError = ex;
            }
            finally
            {
                progressWindow.CloseOperationWindow();
            }
        };

        try
        {
            progressWindow.ShowDialog();
            operationError ??= progressWindow.CancellationError;
            if (wasCanceled && operationError is null)
            {
                return false;
            }

            if (operationError is not null)
            {
                AppDialogWindow.ShowError(this, "Could not burn the CD", operationError.Message);
                return false;
            }

            _baselineState = CaptureEditorState();
            _hasUnsavedChanges = false;
            _draft.CoverArtworkChanged = false;
            _draft.DiscArtworkChanged = false;
            _draft.LyricsChanged = false;
            UpdateDirtyStatus();
            var shareRequest = GlobeBurnShareRequest.FromDraft(_draft);
            await HandleBurnCompletionAsync(shareRequest, showSuccess);
            BurnCompleted?.Invoke(this, EventArgs.Empty);

            return true;
        }
        finally
        {
            _isSaving = false;
            EndOperation();
            if (!IsClosed)
            {
                SetBusy(false);
            }
        }
    }

    private async Task HandleBurnCompletionAsync(
        GlobeBurnShareRequest shareRequest,
        bool showSuccess)
    {
        var globeState = _globeConnectionService.State;
        var isLinked = globeState.IsLinked;
        var canShare = globeState.CanShare;
        var automaticallyShare = canShare
            && SettingsService.Settings.Social.AutomaticallyShareBurns;

        if (automaticallyShare)
        {
            if (!showSuccess)
            {
                // Closing flows share quietly; failures are reconciled by the
                // periodic connection check instead of surprise dialogs.
                try
                {
                    await _globeConnectionService.ShareBurnAsync(shareRequest);
                }
                catch (Exception)
                {
                }
                return;
            }

            // Auto-share runs through the same visible progress window as a
            // manual share (with its built-in Retry), so the editor never
            // appears frozen while the handshake resolves.
            var autoShareResult = ShowShareStatus(shareRequest);
            if (autoShareResult is not null)
            {
                ShowSharedToGlobeConfirmation(
                    autoShareResult,
                    "Burn complete",
                    "Successfully burned and shared to your globe profile!");
            }
            return;
        }

        if (!showSuccess)
        {
            return;
        }

        if (isLinked && !canShare)
        {
            AppDialogWindow.ShowWarning(
                this,
                "Burn complete — sharing unavailable",
                "Your CD has been burned! globe is unavailable right now, so sharing is temporarily disabled.");
            return;
        }

        if (isLinked)
        {
            var share = AppDialogWindow.ShowAction(
                this,
                "Burn complete",
                "Your CD has been burned!",
                "Share to globe");
            if (share)
            {
                var shareResult = ShowShareStatus(shareRequest);
                if (shareResult is not null)
                {
                    ShowSharedToGlobeConfirmation(
                        shareResult,
                        "Shared to globe",
                        "Your burned CD was shared to your globe profile.");
                }
            }
            return;
        }

        var link = AppDialogWindow.ShowAction(
            this,
            "Burn complete",
            "Your CD has been burned!",
            "Link your account to share to the internet");
        if (link && Application.Current.MainWindow is MainWindow mainWindow)
        {
            mainWindow.ActivateFromExternalRequest(openSocialSettings: true);
        }
    }

    private GlobeBurnShareResult? ShowShareStatus(GlobeBurnShareRequest shareRequest)
    {
        var statusWindow = new ShareStatusWindow(
            this,
            cancellationToken => _globeConnectionService.ShareBurnAsync(
                shareRequest,
                cancellationToken));
        statusWindow.ShowDialog();
        return statusWindow.WasSuccessful ? statusWindow.Result : null;
    }

    private void ShowSharedToGlobeConfirmation(
        GlobeBurnShareResult result,
        string title,
        string message)
    {
        var postUri = TryCreateGlobePostUri(result);
        if (postUri is null)
        {
            AppDialogWindow.ShowConfirmationWithIcon(this, title, message, "Resources/mail.ico");
            return;
        }

        AppDialogWindow.ShowConfirmationWithLink(
            this,
            title,
            message,
            "View your post on globe",
            postUri,
            iconPath: "Resources/mail.ico");
    }

    private Uri? TryCreateGlobePostUri(GlobeBurnShareResult result)
    {
        var username = _globeConnectionService.State.Profile?.UsernameWithoutAt;
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(result.PostId))
        {
            return null;
        }

        // globe deep-links posts as /users/<username>?post=<id>.
        return new Uri(
            AppMetadata.GlobeBaseUri,
            $"users/{Uri.EscapeDataString(username)}?post={Uri.EscapeDataString(result.PostId)}");
    }

    private async Task<ArtworkAsset?> TryLoadFetchedArtworkAsync(byte[] data, CancellationToken cancellationToken)
    {
        try
        {
            return await _artworkLoader.LoadAsync(data, cancellationToken);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private void ApplyFetchedText(MusicBrainzTrackData result)
    {
        SetIfPresent(TitleBox, result.Title);
        SetIfPresent(ArtistBox, result.Artist);
        SetIfPresent(AlbumBox, result.Album);
        SetIfPresent(GenreBox, result.Genre);
        SetIfPresent(YearBox, result.Year);
        SetIfPresent(TrackNumberBox, result.TrackNumber);
        SetIfPresent(TrackTotalBox, result.TrackTotal);
        SyncDraftFromForm();
    }

    private bool ApplyFetchedLyrics(LyricsResult? result)
    {
        var replacement = CreateFetchedLyricsReplacement(result);
        if (!replacement.ShouldReplace)
        {
            return false;
        }

        UnsynchronizedLyricsBox.Text = LimitForTextBox(
            UnsynchronizedLyricsBox,
            replacement.Unsynchronized);
        SynchronizedLyricsBox.Text = LimitForTextBox(
            SynchronizedLyricsBox,
            replacement.Synchronized);
        SyncDraftFromForm();

        return !string.IsNullOrWhiteSpace(replacement.Unsynchronized)
            || !string.IsNullOrWhiteSpace(replacement.Synchronized);
    }

    internal static (bool ShouldReplace, string Unsynchronized, string Synchronized)
        CreateFetchedLyricsReplacement(LyricsResult? result)
    {
        if (result?.Status is not (
                LyricsStatus.Synced
                or LyricsStatus.Plain
                or LyricsStatus.Instrumental
                or LyricsStatus.NotFound))
        {
            return (false, string.Empty, string.Empty);
        }

        if (result.Status is LyricsStatus.Instrumental or LyricsStatus.NotFound)
        {
            return (true, string.Empty, string.Empty);
        }

        var unsynchronized = NormalizeLyricsText(result.PlainText);
        if (string.IsNullOrWhiteSpace(unsynchronized) && result.PlainLines.Count > 0)
        {
            unsynchronized = NormalizeLyricsText(string.Join("\n", result.PlainLines));
        }

        if (string.IsNullOrWhiteSpace(unsynchronized))
        {
            unsynchronized = string.Empty;
        }

        var synchronized = string.Empty;
        if (result.Status == LyricsStatus.Synced)
        {
            synchronized = NormalizeLyricsText(result.SyncedText);
            if (string.IsNullOrWhiteSpace(synchronized))
            {
                synchronized = FormatLrc(result.SyncedLines);
            }

            if (string.IsNullOrWhiteSpace(synchronized))
            {
                synchronized = string.Empty;
            }
        }

        return (true, unsynchronized, synchronized);
    }

    private static string FormatLrc(IEnumerable<LyricLine> lines)
    {
        return string.Join("\n", lines.Select(line =>
        {
            var totalMinutes = Math.Max(0, (int)Math.Floor(line.Time.TotalMinutes));
            var seconds = Math.Max(0, line.Time.TotalSeconds - (totalMinutes * 60));
            return $"[{totalMinutes:00}:{seconds.ToString("00.00", CultureInfo.InvariantCulture)}]{line.Text}";
        }));
    }

    internal static (bool UseMusicBrainzRefinement, PlayerLyricsProvider LyricsProvider, string ProviderLabel)
        ResolveBurnLyricsStrategy(BurnLyricsProvider burnLyricsProvider)
    {
        return burnLyricsProvider switch
        {
            BurnLyricsProvider.Lrclib => (false, PlayerLyricsProvider.Lrclib, "LRCLIB"),
            BurnLyricsProvider.LyricsPlus => (false, PlayerLyricsProvider.LyricsPlus, "LyricsPlus"),
            BurnLyricsProvider.MusicBrainzLrclib => (true, PlayerLyricsProvider.Lrclib, "LRCLIB"),
            BurnLyricsProvider.MusicBrainzLyricsPlus => (true, PlayerLyricsProvider.LyricsPlus, "LyricsPlus"),
            _ => (true, PlayerLyricsProvider.Auto, "LyricsPlus / LRCLIB")
        };
    }

    private void ShowFetchNotFound(
        Exception? metadataError,
        Exception? lyricsError,
        LyricsResult? lyricsResult,
        string providerLabel)
    {
        var messages = new List<string>
        {
            metadataError is null
                ? "MusicBrainz could not find a confident metadata match."
                : $"MusicBrainz: {metadataError.Message}"
        };

        if (lyricsError is not null)
        {
            messages.Add($"{providerLabel}: {lyricsError.Message}");
        }
        else if (lyricsResult?.Status == LyricsStatus.Instrumental)
        {
            var sourceLabel = string.IsNullOrWhiteSpace(lyricsResult.TrackInfo?.SourceName)
                ? providerLabel
                : lyricsResult.TrackInfo.SourceName;
            messages.Add($"{sourceLabel} marks this track as instrumental.");
        }
        else
        {
            messages.Add($"{providerLabel} did not find lyrics for this track.");
        }

        var message = string.Join(Environment.NewLine, messages);
        if (lyricsError is null && lyricsResult?.Status == LyricsStatus.Instrumental)
        {
            AppDialogWindow.ShowWarningWithIcon(
                this,
                "Song data and lyrics not found",
                message,
                "Resources/instrumental.ico");
            return;
        }

        AppDialogWindow.ShowWarning(
            this,
            "Song data and lyrics not found",
            message);
    }

    // Timeouts and socket failures otherwise surface as "A task was canceled." or
    // raw HTTP errors; translate them into a connection hint the user can act on.
    internal static Exception CreateFetchConnectionError(string serviceName, Exception exception)
    {
        var cause = exception;
        while (cause.InnerException is not null)
        {
            cause = cause.InnerException;
        }

        if (exception is OperationCanceledException or TimeoutException
            || cause is OperationCanceledException or TimeoutException)
        {
            return new TimeoutException(
                $"The {serviceName} request timed out. Check your internet connection and try again.",
                exception);
        }

        if (exception is HttpRequestException || cause is HttpRequestException or SocketException)
        {
            return new HttpRequestException(
                $"{serviceName} couldn't be reached. Check your internet connection and try again.",
                exception);
        }

        return exception;
    }

    private static string PreferFetched(string? fetched, string fallback)
    {
        return string.IsNullOrWhiteSpace(fetched) ? fallback : fetched;
    }

    private static void SetIfPresent(TextBox textBox, string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            textBox.Text = LimitForTextBox(textBox, value);
        }
    }

    private void LoadDraftIntoEditor(BurnTrackDraft draft)
    {
        _draft = draft;
        _isInitialized = false;
        TitleBox.Text = LimitForTextBox(TitleBox, draft.Title);
        ArtistBox.Text = LimitForTextBox(ArtistBox, draft.Artist);
        AlbumBox.Text = LimitForTextBox(AlbumBox, draft.Album);
        GenreBox.Text = LimitForTextBox(GenreBox, draft.Genre);
        YearBox.Text = LimitForTextBox(YearBox, draft.Year);
        TrackNumberBox.Text = LimitForTextBox(TrackNumberBox, draft.TrackNumber);
        TrackTotalBox.Text = LimitForTextBox(TrackTotalBox, draft.TrackTotal);
        UnsynchronizedLyricsBox.Text = LimitForTextBox(
            UnsynchronizedLyricsBox,
            NormalizeLyricsText(draft.UnsynchronizedLyrics));
        SynchronizedLyricsBox.Text = LimitForTextBox(
            SynchronizedLyricsBox,
            NormalizeLyricsText(draft.SynchronizedLyrics));
        _coverArtworkHash = HashArtwork(draft.CoverArtwork);
        _discArtworkHash = HashArtwork(draft.DiscArtwork);
        _isInitialized = true;
        SyncDraftFromForm();
        UpdatePreviewText();
        ApplyArtworkTint(draft.CoverArtwork?.Preview);
        _baselineState = CaptureEditorState();
        UpdateDirtyState();
        PresentationChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string LimitForTextBox(TextBox textBox, string value)
    {
        return textBox.MaxLength > 0 && value.Length > textBox.MaxLength
            ? value[..textBox.MaxLength]
            : value;
    }

    private void SyncDraftFromForm()
    {
        _draft.Title = TitleBox.Text.Trim();
        _draft.Artist = ArtistBox.Text.Trim();
        _draft.Album = AlbumBox.Text.Trim();
        _draft.Genre = GenreBox.Text.Trim();
        _draft.Year = YearBox.Text.Trim();
        _draft.TrackNumber = TrackNumberBox.Text.Trim();
        _draft.TrackTotal = TrackTotalBox.Text.Trim();
        _draft.UnsynchronizedLyrics = NormalizeLyricsText(UnsynchronizedLyricsBox.Text);
        _draft.SynchronizedLyrics = NormalizeLyricsText(SynchronizedLyricsBox.Text);
    }

    private void UpdatePreviewText()
    {
        SetPreviewField(PreviewTitleText, TitleBox.Text);
        SetPreviewField(PreviewArtistText, ArtistBox.Text);
        SetPreviewField(PreviewAlbumText, AlbumBox.Text);
    }

    private static void SetPreviewField(MarqueeText textBlock, string value)
    {
        var normalized = value.Trim();
        textBlock.Text = normalized;
        textBlock.Visibility = normalized.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task RefreshArtworkUiAsync()
    {
        var cover = _draft.CoverArtwork?.Preview;
        var coverPreview = cover ?? _placeholderArtwork;
        CoverUploadImage.Source = coverPreview;
        BlurredCoverImage.Source = cover;
        ApplyArtworkTint(cover);
        await DiscArtworkPreview.SetArtworkAsync(_draft.DiscArtwork?.Preview);
        await JewelPreview.SetArtworkAsync(
            coverPreview,
            _draft.DiscArtwork?.Preview ?? _defaultDiscArtwork);
        PresentationChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateDirtyState()
    {
        if (!_isInitialized)
        {
            return;
        }

        var current = CaptureEditorState();
        _hasUnsavedChanges = current != _baselineState;
        _draft.CoverArtworkChanged = !string.Equals(
            current.CoverArtworkHash,
            _baselineState.CoverArtworkHash,
            StringComparison.Ordinal);
        _draft.DiscArtworkChanged = !string.Equals(
            current.DiscArtworkHash,
            _baselineState.DiscArtworkHash,
            StringComparison.Ordinal);
        _draft.LyricsChanged = !string.Equals(
                current.UnsynchronizedLyrics,
                _baselineState.UnsynchronizedLyrics,
                StringComparison.Ordinal)
            || !string.Equals(
                current.SynchronizedLyrics,
                _baselineState.SynchronizedLyrics,
                StringComparison.Ordinal);
        UpdateDirtyStatus();
    }

    private BurnEditorState CaptureEditorState()
    {
        return new BurnEditorState(
            TitleBox.Text.Trim(),
            ArtistBox.Text.Trim(),
            AlbumBox.Text.Trim(),
            GenreBox.Text.Trim(),
            YearBox.Text.Trim(),
            TrackNumberBox.Text.Trim(),
            TrackTotalBox.Text.Trim(),
            NormalizeLyricsText(UnsynchronizedLyricsBox.Text),
            NormalizeLyricsText(SynchronizedLyricsBox.Text),
            _coverArtworkHash,
            _discArtworkHash);
    }

    private static string NormalizeLyricsText(string? value)
    {
        return string.IsNullOrEmpty(value)
            ? string.Empty
            : value
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n');
    }

    private void UpdateDirtyStatus()
    {
        DirtyStatusText.Text = _hasUnsavedChanges ? "Unsaved changes" : string.Empty;
        SaveButton.IsEnabled = _hasUnsavedChanges && !_isBusy;
    }

    private static string? HashArtwork(ArtworkAsset? artwork)
    {
        return artwork is null
            ? null
            : Convert.ToHexString(SHA256.HashData(artwork.Data));
    }

    private void ApplyArtworkTint(BitmapSource? cover, bool immediate = false)
    {
        _lastArtworkTintSource = cover;
        var tint = ExtractDominantTint(cover) ?? DefaultGlassTint;
        var transparency = EffectiveGlassTransparency;
        BlurredCoverImage.Opacity = GlassTransparency.ScaleBackdropOpacity(0.16, transparency);
        HeaderGlassGloss.Opacity = GlassTransparency.ScaleGlossOpacity(0.52, transparency);
        AnimateColor(CardTopStop, WithAlpha(Blend(tint, Colors.White, 0.20), GlassTransparency.ScaleBackingAlpha(0x90, transparency)), immediate);
        AnimateColor(CardUpperStop, WithAlpha(Blend(tint, Colors.White, 0.04), GlassTransparency.ScaleBackingAlpha(0x82, transparency)), immediate);
        AnimateColor(CardLowerStop, WithAlpha(Blend(tint, Colors.Black, 0.35), GlassTransparency.ScaleBackingAlpha(0x76, transparency)), immediate);
        AnimateColor(CardBottomStop, WithAlpha(Blend(tint, Colors.Black, 0.22), GlassTransparency.ScaleBackingAlpha(0x84, transparency)), immediate);
        AnimateColor(GlowPrimaryStop, WithAlpha(Blend(tint, Colors.White, 0.56), GlassTransparency.ScaleGlowAlpha(0x76, transparency)), immediate);
        AnimateColor(GlowSecondaryStop, WithAlpha(Blend(tint, Colors.White, 0.10), GlassTransparency.ScaleGlowAlpha(0x1C, transparency)), immediate);
        AnimateBrushColor(RootCard.BorderBrush, WithAlpha(Blend(tint, Colors.White, 0.62), GlassTransparency.ScaleBorderAlpha(0xA5, transparency)), immediate);
    }

    private void BeginOperation()
    {
        _operationCts?.Cancel();
        _operationCts?.Dispose();
        _operationCts = new CancellationTokenSource();
    }

    private void EndOperation()
    {
        _operationCts?.Dispose();
        _operationCts = null;
    }

    private void SetBusy(bool isBusy)
    {
        _isBusy = isBusy;
        FetchButton.IsEnabled = !isBusy;
        ReplaceSongButton.IsEnabled = !isBusy;
        EditorTabs.IsEnabled = !isBusy;
        JewelPreview.IsEnabled = !isBusy;
        CoverUploadButton.IsEnabled = !isBusy;
        DiscUploadTile.IsEnabled = !isBusy;
        CloseButton.IsEnabled = !isBusy;
        CancelButton.IsEnabled = !isBusy;
        UpdateDirtyStatus();
    }

    private readonly record struct BurnEditorState(
        string Title,
        string Artist,
        string Album,
        string Genre,
        string Year,
        string TrackNumber,
        string TrackTotal,
        string UnsynchronizedLyrics,
        string SynchronizedLyrics,
        string? CoverArtworkHash,
        string? DiscArtworkHash);
}
