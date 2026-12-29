using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DbClient.Core.Models;
using DbClient.Core.Services;

namespace DbClient.ViewModels;

public sealed partial class QueryNode(QueryItem item, QueryNode? parent) : ObservableObject
{
    public string Path { get; } = item.Path;
    public string Name { get; } = item.Name;
    public bool IsFolder { get; } = item.IsFolder;
    public QueryNode? Parent { get; } = parent;
    public bool IsRoot => Parent is null;
    public ObservableCollection<QueryNode> Children { get; } = [];

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial bool IsHidden { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToolTip))]
    public partial ConnectionProfile? Link { get; set; }

    public string ToolTip => Link is null ? Path : $"{Path}\nOpens in {Link.Name}";

    public IEnumerable<QueryNode> All() => Children.SelectMany(c => c.All()).Prepend(this);

    public void Update(QueryItem source)
    {
        var old = Children.ToDictionary(c => (c.Path, c.IsFolder));
        var wanted = source.Children.Select(i => old.GetValueOrDefault((i.Path, i.IsFolder)) ?? new QueryNode(i, this)).ToList();
        var keep = wanted.ToHashSet();
        for (var i = Children.Count - 1; i >= 0; i--)
            if (!keep.Contains(Children[i])) Children.RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
        {
            if (i >= Children.Count) Children.Add(wanted[i]);
            else if (Children[i] != wanted[i])
            {
                if (old.ContainsValue(wanted[i])) Children.Move(Children.IndexOf(wanted[i]), i);
                else Children.Insert(i, wanted[i]);
            }
            wanted[i].Update(source.Children[i]);
        }
    }
}
