using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Lancir.App.Controls;
using Lancir.App.Services;
using Lancir.App.ViewModels;
using Lancir.Core.Models;
using Lancir.Core.Services;

namespace Lancir.App.Views;

public partial class LibraryView : UserControl
{
    private Point _dragStart;

    /// <summary>Son tek basışın üstüne geldiği oyun; çift tıklamada bu başlar.</summary>
    private LibraryGameViewModel? _pressedGame;

    private bool _isDoubleClick;

    public LibraryView()
    {
        InitializeComponent();
    }

    private void OnFilterButtonClick(object sender, RoutedEventArgs e) => FilterPopup.IsOpen = true;

    // ---- klavye ----

    /// <summary>
    /// Ctrl+F arama, ok tuşları seçim, Enter başlatma, Esc aramayı temizleme. Metin kutusundayken tuşlar onundur; yalnızca arama
    /// kutusunda Aşağı/Enter listeye geçer, Esc temizler. Odak detay panelindeyken (<paramref name="focusInDetails"/>) ok tuşları ve
    /// Enter panele bırakılır.
    /// </summary>
    public void HandleKey(KeyEventArgs e, bool focusInDetails)
    {
        if (DataContext is not LibraryViewModel library || IsFocusInPopup())
        {
            return;
        }

        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
            return;
        }

        var inSearch = SearchBox.IsKeyboardFocusWithin;
        if (Keyboard.Modifiers != ModifierKeys.None
            || (!inSearch && Keyboard.FocusedElement is TextBoxBase or PasswordBox))
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (!string.IsNullOrEmpty(library.SearchText))
            {
                library.SearchText = "";
                e.Handled = true;
            }
            else if (inSearch)
            {
                GamesHost.Focus();
                e.Handled = true;
            }

            return;
        }

        if (focusInDetails)
        {
            return;
        }

        if (inSearch)
        {
            if (e.Key is Key.Down or Key.Enter && library.HasVisibleGames)
            {
                EnterList(library);
                e.Handled = true;
            }

            return;
        }

        NavigationDirection? direction = e.Key switch
        {
            Key.Left => NavigationDirection.Left,
            Key.Right => NavigationDirection.Right,
            Key.Up => NavigationDirection.Up,
            Key.Down => NavigationDirection.Down,
            _ => null,
        };
        if (direction is { } d)
        {
            MoveSelection(library, d, e.IsRepeat);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && !e.IsRepeat && library.HighlightedGame is { } game)
        {
            library.LaunchGameCommand.Execute(game);
            e.Handled = true;
        }
    }

    /// <summary>Açık bir menü ya da açılır kutu (filtreler) kendi tuşlarını kullanır.</summary>
    private bool IsFocusInPopup() =>
        Keyboard.FocusedElement is Visual focused && PresentationSource.FromVisual(focused) != PresentationSource.FromVisual(this);

    /// <summary>Aramadan listeye geçer: seçim sonuçlardaysa kalır, değilse ilk sonuç seçilir.</summary>
    private void EnterList(LibraryViewModel library)
    {
        GamesHost.Focus();
        var games = library.GamesView.Cast<LibraryGameViewModel>().ToList();
        var index = library.HighlightedGame is { } current ? games.IndexOf(current) : -1;
        if (index < 0)
        {
            index = 0;
            library.SelectGame(games[index]);
        }

        ShowGame(index);
    }

    private void MoveSelection(LibraryViewModel library, NavigationDirection direction, bool repeating)
    {
        GamesHost.Focus(); // sonraki Enter, az önce tıklanmış bir düğmeye değil oyuna gitsin
        var games = library.GamesView.Cast<LibraryGameViewModel>().ToList();
        var current = library.HighlightedGame is { } highlighted ? games.IndexOf(highlighted) : -1;
        var columns = library.IsListView ? 1 : (ItemsPanel() as VirtualizingWrapPanel)?.Columns ?? 1;
        var next = LibraryNavigation.Move(current, games.Count, columns, direction);
        if (next < 0)
        {
            return;
        }

        if (next != current)
        {
            library.StepTo(games[next], repeating);
        }

        ShowGame(next);
    }

    /// <summary>Oyunu görünür alana kaydırır; yerleşimden sonra, çünkü seçim detay panelini açıp sütun sayısını değiştirebilir.</summary>
    private void ShowGame(int index) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (ItemsPanel() is { } panel && index < GamesCount())
        {
            panel.BringIndexIntoViewPublic(index);
        }
    });

    private ItemsControl ActiveItems => ListItems.Visibility == Visibility.Visible ? ListItems : GridItems;

    private int GamesCount() => ActiveItems.Items.Count;

    private VirtualizingPanel? ItemsPanel() => FindPanel(ActiveItems);

    private static VirtualizingPanel? FindPanel(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as VirtualizingPanel ?? FindPanel(child)) is { } panel)
            {
                return panel;
            }
        }

        return null;
    }

    // ---- oyun menüsü ----

    /// <summary>Oyun menüsünün "Durum" listesi: oyunun şimdiki durumu işaretli gelir.</summary>
    private void OnStatusSubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.MenuItem { DataContext: LibraryGameViewModel game } parent)
        {
            return;
        }

        parent.Items.Clear();
        foreach (var (label, status) in new[]
                 {
                     ("Oynuyorum", GameStatus.Playing), ("Bitirdim", GameStatus.Finished),
                     ("Bıraktım", GameStatus.Dropped), ("Listede", GameStatus.Backlog),
                 })
        {
            var item = new System.Windows.Controls.MenuItem { Header = Loc.T(label), IsCheckable = true, IsChecked = game.Status == status };
            item.Click += (_, _) => game.Status = status;
            parent.Items.Add(item);
        }
    }

    /// <summary>Fills the game menu's "Özel kütüphaneye ekle" list with the user's libraries, ticking the ones the game is in.</summary>
    private void OnLibrariesSubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.MenuItem { DataContext: LibraryGameViewModel game } parent || DataContext is not LibraryViewModel library)
        {
            return;
        }

        parent.Items.Clear();
        var custom = library.Scopes.Where(s => s.IsCustom).ToList();
        if (custom.Count == 0)
        {
            parent.Items.Add(new System.Windows.Controls.MenuItem { Header = Lancir.App.Services.Loc.T("Henüz özel kütüphane yok (soldaki + menüsünden oluşturun)"), IsEnabled = false });
            return;
        }

        foreach (var scope in custom)
        {
            var item = new System.Windows.Controls.MenuItem { Header = scope.Title, IsCheckable = true, IsChecked = library.IsInLibrary(scope, game) };
            item.Click += (_, _) => library.ToggleGameInLibrary(scope, game);
            parent.Items.Add(item);
        }
    }

    /// <summary>Opens the add menu (Steam game / by hand) under the button.</summary>
    private void OnAddGameClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    private void OnCardClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not LibraryViewModel viewModel ||
            sender is not FrameworkElement { DataContext: LibraryGameViewModel gameViewModel })
        {
            return;
        }

        GamesHost.Focus();
        if (_isDoubleClick)
        {
            // İlk tık detay panelini açıp kartları kaydırmış olabilir: ikinci tık başka karta denk gelse de ilk tıklanan oyun başlar.
            _isDoubleClick = false;
            var game = _pressedGame ?? gameViewModel;
            viewModel.SelectGame(game);
            viewModel.LaunchGameCommand.Execute(game);
            return;
        }

        viewModel.SelectGame(gameViewModel);
    }

    private void OnItemMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        _isDoubleClick = e.ClickCount == 2; // başlatma tuş bırakılınca: basılı tutup sürüklemek yine sıralamadır
        if (e.ClickCount == 1)
        {
            _pressedGame = (sender as FrameworkElement)?.DataContext as LibraryGameViewModel;
        }
    }

    private void OnItemMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed ||
            sender is not FrameworkElement { DataContext: LibraryGameViewModel gameViewModel } element)
        {
            return;
        }

        var delta = e.GetPosition(null) - _dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _isDoubleClick = false;
        DragDrop.DoDragDrop(element, new DataObject(typeof(LibraryGameViewModel), gameViewModel), DragDropEffects.Move);
    }

    private void OnItemDragOver(object sender, DragEventArgs e)
    {
        var canDrop = e.Data.GetDataPresent(typeof(LibraryGameViewModel));
        e.Effects = canDrop ? DragDropEffects.Move : DragDropEffects.None;

        if (canDrop && sender is FrameworkElement { DataContext: LibraryGameViewModel target })
        {
            target.IsDropTarget = !ReferenceEquals(target, e.Data.GetData(typeof(LibraryGameViewModel)));
        }

        e.Handled = true;
    }

    private void OnItemDragLeave(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LibraryGameViewModel target })
        {
            target.IsDropTarget = false;
        }
    }

    private async void OnItemDrop(object sender, DragEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: LibraryGameViewModel target })
        {
            return;
        }

        target.IsDropTarget = false;

        if (DataContext is LibraryViewModel viewModel &&
            e.Data.GetData(typeof(LibraryGameViewModel)) is LibraryGameViewModel dragged)
        {
            await viewModel.MoveGameAsync(dragged, target);
        }

        e.Handled = true;
    }
}
