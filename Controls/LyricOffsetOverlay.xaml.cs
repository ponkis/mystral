using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Mystral.Services;

namespace Mystral.Controls;

public partial class LyricOffsetOverlay : UserControl
{
    private TimeSpan _currentOffset = TimeSpan.Zero;
    private bool _suppressCommitOnLostFocus;

    public LyricOffsetOverlay()
    {
        InitializeComponent();
    }

    public event EventHandler<int>? StepRequested;
    public event EventHandler<TimeSpan>? OffsetEntered;
    public event EventHandler? EditingStateChanged;

    public bool IsEditing { get; private set; }

    public bool IsOverlayActive => IsMouseOver || IsEditing;

    public void SetOffset(TimeSpan offset)
    {
        _currentOffset = LyricOffsetStore.NormalizeOffset(offset);
        UpdateDisplayedText();
    }

    private void UpdateDisplayedText()
    {
        var formatted = LyricOffsetStore.FormatOffsetText(_currentOffset, includeUnitSuffix: !IsEditing);
        if (!string.Equals(OffsetTextBox.Text, formatted, StringComparison.Ordinal))
        {
            OffsetTextBox.Text = formatted;
        }

        if (IsEditing && OffsetTextBox.IsKeyboardFocusWithin)
        {
            OffsetTextBox.SelectAll();
        }
    }

    private void RootHitSurface_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    private void RootHitSurface_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    private void PrevButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        StepRequested?.Invoke(this, -1);
    }

    private void NextButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        StepRequested?.Invoke(this, 1);
    }

    private void OffsetTextBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!OffsetTextBox.IsKeyboardFocusWithin)
        {
            OffsetTextBox.Focus();
            e.Handled = true;
        }
    }

    private void OffsetTextBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        IsEditing = true;
        OffsetInputBorder.Background = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
        OffsetInputBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xDC, 0xE9, 0xEE));
        UpdateDisplayedText();
        _ = Dispatcher.BeginInvoke(() =>
        {
            if (OffsetTextBox.IsKeyboardFocusWithin)
            {
                OffsetTextBox.SelectAll();
            }
        }, DispatcherPriority.Input);
        EditingStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OffsetTextBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        var shouldCommit = IsEditing && !_suppressCommitOnLostFocus;
        EndEditVisualState();

        if (shouldCommit)
        {
            CommitTextInput();
        }
        else
        {
            UpdateDisplayedText();
        }

        EditingStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OffsetTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Up:
                e.Handled = true;
                StepRequested?.Invoke(this, 1);
                break;
            case Key.Down:
                e.Handled = true;
                StepRequested?.Invoke(this, -1);
                break;
            case Key.Enter:
                e.Handled = true;
                CommitTextInput();
                ReturnFocusToHostWindow();
                break;
            case Key.Escape:
                e.Handled = true;
                _suppressCommitOnLostFocus = true;
                UpdateDisplayedText();
                ReturnFocusToHostWindow();
                _suppressCommitOnLostFocus = false;
                break;
        }
    }

    private void EndEditVisualState()
    {
        IsEditing = false;
        OffsetInputBorder.Background = Brushes.Transparent;
        OffsetInputBorder.BorderBrush = Brushes.Transparent;
    }

    private void CommitTextInput()
    {
        if (LyricOffsetStore.TryParseOffsetText(OffsetTextBox.Text, out var parsed))
        {
            _currentOffset = parsed;
            UpdateDisplayedText();
            OffsetEntered?.Invoke(this, parsed);
            return;
        }

        UpdateDisplayedText();
    }

    private void ReturnFocusToHostWindow()
    {
        EndEditVisualState();
        UpdateDisplayedText();
        var window = Window.GetWindow(this);
        if (window is not null)
        {
            window.Focus();
        }
        else
        {
            Keyboard.ClearFocus();
        }
        EditingStateChanged?.Invoke(this, EventArgs.Empty);
    }
}
