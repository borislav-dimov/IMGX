using System.Collections;
using System.Globalization;
using System.Text;
using IMGX.App.Services;
using IMGX.Binary;
using IMGX.Core.Interfaces;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace IMGX.App.Views;

public sealed record HexRowItem(string OffsetHex, string HexBytes, string TextColumn, Brush RowBackground);
public sealed record BookmarkRowItem(BinaryBookmark Bookmark, string OffsetHex, string Label);

public sealed class VirtualHexRowList : IList, IReadOnlyList<HexRowItem>
{
    private readonly IBinaryDataSource _source;
    private readonly int _bytesPerRow;
    private readonly bool _utf8Mode;
    private readonly long _highlightStart;
    private readonly long _highlightEnd;
    private readonly Brush _normalBg;
    private readonly Brush _highlightBg;

    public VirtualHexRowList(
        IBinaryDataSource source,
        int bytesPerRow,
        bool utf8Mode,
        long highlightStart,
        long highlightLength,
        Brush normalBg,
        Brush highlightBg)
    {
        _source = source;
        _bytesPerRow = Math.Max(8, bytesPerRow);
        _utf8Mode = utf8Mode;
        _highlightStart = highlightStart;
        _highlightEnd = highlightStart + Math.Max(0, highlightLength - 1);
        _normalBg = normalBg;
        _highlightBg = highlightBg;
        Count = source.Length == 0 ? 0 : (int)Math.Min(int.MaxValue, (source.Length + _bytesPerRow - 1) / _bytesPerRow);
    }

    public int Count { get; }
    public bool IsFixedSize => true;
    public bool IsReadOnly => true;
    public bool IsSynchronized => false;
    public object SyncRoot => this;

    public HexRowItem this[int index]
    {
        get
        {
            long rowOff = (long)index * _bytesPerRow;
            byte[] bytes;
            try
            {
                bytes = _source.ReadBytes(rowOff, _bytesPerRow);
            }
            catch
            {
                bytes = [];
            }

            var hexSb = new StringBuilder(_bytesPerRow * 3 + 2);
            var txtSb = new StringBuilder(_bytesPerRow);

            for (int i = 0; i < _bytesPerRow; i++)
            {
                if (i < bytes.Length) hexSb.Append(bytes[i].ToString("X2")).Append(' ');
                else hexSb.Append("   ");
                if (i == _bytesPerRow / 2 - 1) hexSb.Append(' ');
            }

            if (_utf8Mode)
            {
                foreach (var ch in Encoding.UTF8.GetString(bytes))
                    txtSb.Append(char.IsControl(ch) ? '.' : ch);
            }
            else
            {
                foreach (var b in bytes)
                    txtSb.Append(b is >= 32 and <= 126 ? (char)b : '.');
            }

            long rowEnd = rowOff + bytes.Length - 1;
            bool overlaps = bytes.Length > 0 && rowOff <= _highlightEnd && rowEnd >= _highlightStart;
            return new HexRowItem(rowOff.ToString("X8"), hexSb.ToString(), txtSb.ToString(), overlaps ? _highlightBg : _normalBg);
        }
    }

    object? IList.this[int index]
    {
        get => this[index];
        set => throw new NotSupportedException();
    }

    public IEnumerator<HexRowItem> GetEnumerator()
    {
        for (int i = 0; i < Count; i++) yield return this[i];
    }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public int Add(object? value) => throw new NotSupportedException();
    public void Clear() => throw new NotSupportedException();
    public bool Contains(object? value) => IndexOf(value) >= 0;
    public int IndexOf(object? value)
    {
        if (value is HexRowItem item &&
            long.TryParse(item.OffsetHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long off))
        {
            long idx = off / _bytesPerRow;
            if (idx >= 0 && idx < Count) return (int)idx;
        }
        return -1;
    }
    public void Insert(int index, object? value) => throw new NotSupportedException();
    public void Remove(object? value) => throw new NotSupportedException();
    public void RemoveAt(int index) => throw new NotSupportedException();
    public void CopyTo(Array array, int index) => throw new NotSupportedException();
}

public sealed partial class BinaryView : UserControl
{
    private readonly AppWorkspaceService _workspace;
    private readonly ThemeService _theme;
    private IReadOnlyList<BinarySearchMatch> _matches = [];
    private int _matchIdx = -1;
    private int _bytesPerRow = 16;
    private bool _initialized;
    private bool _suppressSelection;

    public BinaryView(AppWorkspaceService workspace, ThemeService theme)
    {
        _workspace = workspace;
        _theme = theme;
        InitializeComponent();
        _bytesPerRow = Math.Clamp(_workspace.Settings.HexBytesPerRow, 8, 32);
        RowWidthCombo.SelectedIndex = _bytesPerRow switch { 8 => 0, 24 => 2, 32 => 3, _ => 1 };
        _initialized = true;

        _workspace.HexNavigationRequested += (off, len) => DispatcherQueue.TryEnqueue(() => NavigateToOffset(off, len));
        _workspace.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppWorkspaceService.ActiveTab))
                DispatcherQueue.TryEnqueue(Refresh);
        };
        _theme.ThemeChanged += () => DispatcherQueue.TryEnqueue(Refresh);
        Loaded += (_, _) => Refresh();
    }

    public void FocusOffsetBox() => OffsetJumpBox.Focus(FocusState.Programmatic);
    public void FocusSearchBox() => HexSearchBox.Focus(FocusState.Programmatic);

    public void Refresh()
    {
        if (!_initialized) return;
        var tab = _workspace.ActiveTab;
        if (tab?.BinarySource is null)
        {
            HexListView.ItemsSource = null;
            InspectorListView.ItemsSource = null;
            SelectionSummaryText.Text = "No file opened.";
            return;
        }

        var normalBg = _theme.GetBrush(_theme.CurrentPalette.SecondarySurface);
        var hlBg = _theme.GetBrush(_theme.CurrentPalette.SelectedSurface);
        HexListView.ItemsSource = new VirtualHexRowList(
            tab.BinarySource,
            _bytesPerRow,
            Utf8ModeToggle.IsChecked == true,
            tab.SelectedHexOffset,
            tab.SelectedHexLength,
            normalBg,
            hlBg);

        RefreshBookmarks();
        UpdateInspector(tab.SelectedHexOffset);
        ScrollToOffset(tab.SelectedHexOffset);
    }

    public void NavigateToOffset(long offset, long length = 1)
    {
        if (!_initialized) return;
        var tab = _workspace.ActiveTab;
        if (tab?.BinarySource is null) return;
        tab.SelectedHexOffset = Math.Clamp(offset, 0, Math.Max(0, tab.BinarySource.Length - 1));
        tab.SelectedHexLength = Math.Max(1, length);
        SelectionLengthBox.Text = tab.SelectedHexLength.ToString();
        Refresh();
    }

    private void ScrollToOffset(long offset)
    {
        if (!HexListView.IsLoaded) return;
        int row = (int)(offset / _bytesPerRow);
        if (HexListView.ItemsSource is IList list && row >= 0 && row < list.Count)
        {
            _suppressSelection = true;
            try
            {
                HexListView.SelectedIndex = row;
                HexListView.ScrollIntoView(list[row], ScrollIntoViewAlignment.Leading);
            }
            catch { }
            finally { _suppressSelection = false; }
        }
    }

    private void UpdateInspector(long offset)
    {
        var tab = _workspace.ActiveTab;
        if (tab?.BinarySource is null) return;

        InspectorOffsetLabel.Text = $"0x{offset:X8} ({offset:N0})";
        SelectionSummaryText.Text = $"Offset: 0x{offset:X8}  |  Selection: {tab.SelectedHexLength:N0} B  |  File: {tab.BinarySource.Length:N0} B";

        var sample = tab.BinarySource.ReadBytes(offset, 16);
        bool bigEndian = EndianToggle.IsChecked == true;
        EndianToggle.Content = bigEndian ? "Big-Endian" : "Little-Endian";
        InspectorListView.ItemsSource = DataInspectorService.Inspect(sample, bigEndian);
    }

    private void OnRowSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized || _suppressSelection) return;
        var tab = _workspace.ActiveTab;
        if (tab?.BinarySource is null || HexListView.SelectedIndex < 0) return;
        long off = (long)HexListView.SelectedIndex * _bytesPerRow;
        tab.SelectedHexOffset = off;
        UpdateInspector(off);
    }

    private void OnJumpClick(object sender, RoutedEventArgs e) => TryJump();
    private void OnOffsetKeyDown(object sender, KeyRoutedEventArgs e) { if (e.Key == VirtualKey.Enter) TryJump(); }

    private void TryJump()
    {
        var raw = OffsetJumpBox.Text?.Trim() ?? "";
        if (string.IsNullOrEmpty(raw)) return;
        long off;
        if (raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (!long.TryParse(raw[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out off)) return;
        }
        else if (!long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out off))
        {
            if (!long.TryParse(raw, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out off)) return;
        }
        NavigateToOffset(off, 1);
    }

    private void OnSearchClick(object sender, RoutedEventArgs e) => RunSearch();
    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e) { if (e.Key == VirtualKey.Enter) RunSearch(); }

    private void RunSearch()
    {
        var tab = _workspace.ActiveTab;
        if (tab?.BinarySource is null || string.IsNullOrWhiteSpace(HexSearchBox.Text)) return;

        var mode = SearchModeCombo.SelectedIndex switch
        {
            0 => BinarySearchMode.HexPattern,
            1 => BinarySearchMode.Ascii,
            2 => BinarySearchMode.Utf8,
            3 => BinarySearchMode.Utf16Le,
            _ => BinarySearchMode.Utf16Be
        };
        _matches = BinarySearchService.Search(tab.BinarySource, HexSearchBox.Text, mode);
        _matchIdx = _matches.Count > 0 ? 0 : -1;
        if (_matchIdx >= 0)
        {
            var m = _matches[0];
            NavigateToOffset(m.Offset, m.Length);
            SelectionSummaryText.Text = $"Match 1/{_matches.Count} at 0x{m.Offset:X8}";
        }
        else
        {
            SelectionSummaryText.Text = "No matches found.";
        }
    }

    private void OnNextMatchClick(object sender, RoutedEventArgs e)
    {
        if (_matches.Count == 0) return;
        _matchIdx = (_matchIdx + 1) % _matches.Count;
        var m = _matches[_matchIdx];
        NavigateToOffset(m.Offset, m.Length);
        SelectionSummaryText.Text = $"Match {_matchIdx + 1}/{_matches.Count} at 0x{m.Offset:X8}";
    }

    private void OnPrevMatchClick(object sender, RoutedEventArgs e)
    {
        if (_matches.Count == 0) return;
        _matchIdx = (_matchIdx - 1 + _matches.Count) % _matches.Count;
        var m = _matches[_matchIdx];
        NavigateToOffset(m.Offset, m.Length);
        SelectionSummaryText.Text = $"Match {_matchIdx + 1}/{_matches.Count} at 0x{m.Offset:X8}";
    }

    private void OnRowWidthChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        if (RowWidthCombo.SelectedItem is ComboBoxItem ci && int.TryParse(ci.Tag?.ToString(), out int w))
        {
            _bytesPerRow = w;
            Refresh();
        }
    }

    private void OnTextModeChanged(object sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        Refresh();
    }
    private void OnEndianChanged(object sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        if (_workspace.ActiveTab is { } tab)
            UpdateInspector(tab.SelectedHexOffset);
    }

    private void OnLengthKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && _workspace.ActiveTab is { } tab && long.TryParse(SelectionLengthBox.Text, out long len))
        {
            tab.SelectedHexLength = Math.Clamp(len, 1, 1024 * 1024);
            Refresh();
        }
    }

    private void OnCopyHexClick(object sender, RoutedEventArgs e)
    {
        var tab = _workspace.ActiveTab;
        if (tab?.BinarySource is null) return;
        int len = (int)Math.Clamp(tab.SelectedHexLength, 1, 65536);
        var bytes = tab.BinarySource.ReadBytes(tab.SelectedHexOffset, len);
        UiHelpers.CopyText(string.Join(" ", bytes.Select(b => b.ToString("X2"))));
    }

    private async void OnExportRangeClick(object sender, RoutedEventArgs e)
    {
        var tab = _workspace.ActiveTab;
        if (tab?.BinarySource is null) return;
        var outPath = await UiHelpers.PickSaveFileAsync($"slice_0x{tab.SelectedHexOffset:X}", "Binary", ".bin");
        if (string.IsNullOrWhiteSpace(outPath)) return;

        long remaining = Math.Min(tab.SelectedHexLength, tab.BinarySource.Length - tab.SelectedHexOffset);
        long pos = tab.SelectedHexOffset;
        await using var fs = File.Create(outPath);
        var buf = new byte[64 * 1024];
        while (remaining > 0)
        {
            int toRead = (int)Math.Min(buf.Length, remaining);
            int read = tab.BinarySource.Read(pos, buf.AsSpan(0, toRead));
            if (read <= 0) break;
            await fs.WriteAsync(buf.AsMemory(0, read));
            pos += read;
            remaining -= read;
        }
    }

    private void OnAddBookmarkClick(object sender, RoutedEventArgs e)
    {
        var tab = _workspace.ActiveTab;
        if (tab is null) return;
        int len = (int)Math.Clamp(tab.SelectedHexLength, 1, 1024 * 1024);
        tab.Bookmarks.Add(new BinaryBookmark(Guid.NewGuid().ToString("N"), $"Bookmark @ 0x{tab.SelectedHexOffset:X}", tab.SelectedHexOffset, len));
        RefreshBookmarks();
    }

    private void RefreshBookmarks()
    {
        var tab = _workspace.ActiveTab;
        BookmarksList.ItemsSource = tab?.Bookmarks
            .Select(b => new BookmarkRowItem(b, $"0x{b.Offset:X8}", b.Label))
            .ToList();
    }

    private void OnBookmarkClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is BookmarkRowItem bm)
            NavigateToOffset(bm.Bookmark.Offset, bm.Bookmark.Length);
    }
}
