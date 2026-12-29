using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DbClient.App.Services;
using DbClient.Core.Models;
using DbClient.ViewModels;

namespace DbClient.App.Views;

public partial class QueriesView : UserControl
{
    private Point? _dragFrom;

    public QueriesView() => InitializeComponent();

    private MainViewModel Main => (MainViewModel)DataContext;

    private QueryNode? Selected => Tree.SelectedItem as QueryNode;

    private static QueryNode? NodeAt(object source)
    {
        var d = source as DependencyObject;
        while (d is not null and not TreeViewItem) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return (d as TreeViewItem)?.DataContext as QueryNode;
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e) =>
        _dragFrom = NodeAt(e.OriginalSource) is { IsRoot: false } ? e.GetPosition(Tree) : null;

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragFrom is not { } from || e.LeftButton != MouseButtonState.Pressed || Main.Sheet is not null) return;
        var by = e.GetPosition(Tree) - from;
        if (Math.Abs(by.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(by.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragFrom = null;
        if (Selected is { IsRoot: false } node) DragDrop.DoDragDrop(Tree, new DataObject(typeof(QueryNode), node), DragDropEffects.Move);
    }

    private (QueryNode Node, QueryNode Folder)? DropOf(DragEventArgs e)
    {
        if (e.Data.GetData(typeof(QueryNode)) is not QueryNode node) return null;
        var over = NodeAt(e.OriginalSource) ?? Main.QueryRoots.FirstOrDefault();
        return (over is { IsFolder: false } ? over.Parent : over) is { } folder && Main.CanMoveQuery(node, folder) ? (node, folder) : null;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(typeof(QueryNode))) return;
        e.Effects = DropOf(e) is null ? DragDropEffects.None : DragDropEffects.Move;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(typeof(QueryNode))) return;
        e.Handled = true;
        if (DropOf(e) is var (node, folder)) _ = Main.MoveQueryAsync(node, folder);
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || NodeAt(e.OriginalSource) is not { IsFolder: false } node) return;
        Open(node);
        e.Handled = true;
    }

    private async void Open(QueryNode node)
    {
        await Main.OpenQueryFileCommand.ExecuteAsync(node);
        FocusEditor?.Invoke();
    }

    public Action? FocusEditor { get; set; }

    private void OnRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (NodeAt(e.OriginalSource) is { } node) node.IsSelected = true;
        Tree.Focus();
    }

    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape when Main.QuerySearch.Length > 0:
                Main.QuerySearch = "";
                break;
            case Key.Enter or Key.Down:
                if (Main.QueryRoots.SelectMany(r => r.All()).FirstOrDefault(n => n is { IsFolder: false, IsHidden: false }) is not { } first) return;
                first.IsSelected = true;
                if (e.Key == Key.Enter) Open(first);
                else Tree.Focus();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void OnTreeKeyDown(object sender, KeyEventArgs e)
    {
        if (Selected is not { } node) return;
        switch (e.Key, Keyboard.Modifiers)
        {
            case (Key.Enter, ModifierKeys.None) when !node.IsFolder: Open(node); break;
            case (Key.Enter, ModifierKeys.None): node.IsExpanded = !node.IsExpanded; break;
            case (Key.F2, ModifierKeys.None): Run(Main.RenameQueryCommand); break;
            case (Key.Delete, ModifierKeys.None): Run(Main.DeleteQueryCommand); break;
            case (Key.F5, ModifierKeys.None): Main.RefreshQueriesCommand.Execute(null); break;
            case (Key.C, ModifierKeys.Control): Platform.CopyText(node.Path); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Run(System.Windows.Input.ICommand command)
    {
        if (command.CanExecute(Selected)) command.Execute(Selected);
    }

    private void OnMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (Selected is not { } node || Main.QueryRoots.FirstOrDefault() is not { } root)
        {
            e.Handled = true;
            return;
        }
        OpenItem.Visibility = node.IsFolder ? Visibility.Collapsed : Visibility.Visible;
        MoveItem.Visibility = RenameItem.Visibility = DeleteItem.Visibility = node.IsRoot ? Visibility.Collapsed : Visibility.Visible;

        LinkItem.Items.Clear();
        LinkItem.Items.Add(Choice(node.IsRoot ? "The one that's open" : "Same as its folder", node.Link is null, () => Main.LinkQuery(node, null)));
        LinkItem.Items.Add(new Separator());
        foreach (var profile in Main.Connections.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
            LinkItem.Items.Add(Choice(profile.Name, node.Link?.Id == profile.Id, () => Main.LinkQuery(node, profile), profile));

        MoveItem.Items.Clear();
        foreach (var folder in root.All().Where(n => n.IsFolder && Main.CanMoveQuery(node, n)))
            MoveItem.Items.Add(Choice(folder.IsRoot ? folder.Name : folder.Path[(root.Path.Length + 1)..], false, () => _ = Main.MoveQueryAsync(node, folder)));
        MoveItem.IsEnabled = MoveItem.Items.Count > 0;
    }

    private static MenuItem Choice(string text, bool isChecked, Action run, ConnectionProfile? profile = null)
    {
        var item = new MenuItem { Header = new TextBlock { Text = text }, IsChecked = isChecked, ToolTip = profile is null ? null : ProfileText.Location(profile) };
        item.Click += (_, _) => run();
        return item;
    }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        if (Selected is { IsFolder: false } node) Open(node);
    }

    private void OnNewQuery(object sender, RoutedEventArgs e) => Run(Main.NewQueryFileCommand);

    private void OnNewFolder(object sender, RoutedEventArgs e) => Run(Main.NewQueryFolderCommand);

    private void OnRename(object sender, RoutedEventArgs e) => Run(Main.RenameQueryCommand);

    private void OnDelete(object sender, RoutedEventArgs e) => Run(Main.DeleteQueryCommand);

    private void OnShowInFolder(object sender, RoutedEventArgs e) => Run(Main.ShowQueryInFolderCommand);

    private void OnRefresh(object sender, RoutedEventArgs e) => Main.RefreshQueriesCommand.Execute(null);

    private void OnCopyPath(object sender, RoutedEventArgs e)
    {
        if (Selected is { } node) Platform.CopyText(node.Path);
    }
}
