using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using KspFlightPlanner.App.Views;
using AvalonDock;
using AvalonDock.Controls;
using AvalonDock.Layout;
using AvalonDock.Layout.Serialization;

namespace KspFlightPlanner.App;

/// <summary>
/// The docking layout for one <see cref="Workspace"/>: which panes are open, where (floating windows and their screens
/// included), and how big. It is saved when the window closes and restored at the next start; Reset puts back the
/// designed default, and named layouts can be saved and applied (Window › Layouts).
/// </summary>
public sealed class DockWorkspace
{
    // Bump when the default layouts change enough that old saved layouts should be dropped.
    private const int LayoutVersion = 6;

    private readonly DockingManager _dock;
    private readonly MainViewModel _viewModel;
    private readonly string _file;
    private readonly string _namedFolder;
    private readonly Dictionary<string, FrameworkElement> _views = [];

    public DockWorkspace(DockingManager dock, Workspace workspace, MainViewModel viewModel, string folder)
    {
        _dock = dock;
        Workspace = workspace;
        _viewModel = viewModel;
        _file = Path.Combine(folder, $"layout-{workspace.FileName()}.v{LayoutVersion}.xml");
        _namedFolder = Path.Combine(folder, "layouts", workspace.FileName());
        _dock.ActiveContentChanged += (_, _) => ReportActiveDocument();
    }

    public Workspace Workspace { get; }

    /// <summary>The document pane in front changed (its id); tool panes taking focus don't count.</summary>
    public event Action<string>? ActiveDocumentChanged;

    /// <summary>Says which document is in front (on switching to this workspace, its documents are the ones that count).</summary>
    public void ReportActiveDocument()
    {
        // Focus on a document pane (wherever it's docked) makes it the active one; with nothing focused yet (just loaded),
        // the tab in front in the middle is.
        var content = _dock.Layout.ActiveContent is { } active && Panes.Find(active.ContentId) is { IsDocument: true }
            ? active
            : _dock.Layout.ActiveContent is null ? _dock.Layout.Descendents().OfType<LayoutDocumentPane>().FirstOrDefault()?.SelectedContent : null;
        if (content?.ContentId is { } id) ActiveDocumentChanged?.Invoke(id);
    }

    /// <summary>Restores the saved layout, or sets up the default one if there is none (or it can't be read).</summary>
    public void Load()
    {
        if (!TryLoad(_file)) Reset();
        else AddNewPanes();
        DeleteOldLayouts();
    }

    // Panes added to a workspace's default layout since layouts were last dropped (LayoutVersion): a layout saved before
    // they existed gets them once. One the player closes afterwards stays in the layout as closed, so it isn't added again.
    private static readonly Dictionary<Workspace, string[]> AddedPanes = new()
    {
        [Workspace.Engineering] = [Panes.Designs, Panes.Design],
        [Workspace.MissionControl] = [Panes.Asteroids, Panes.Crew, Panes.Astronaut, Panes.KerbinResources, Panes.Dispatcher],
    };

    private void AddNewPanes()
    {
        if (!AddedPanes.TryGetValue(Workspace, out var ids)) return;
        foreach (var id in ids)
        {
            var there = _dock.Layout.Descendents().OfType<LayoutContent>().Any(c => c.ContentId == id) || _dock.Layout.Hidden.Any(c => c.ContentId == id);
            if (!there) Show(id, activate: false);
        }
    }

    public void Save()
    {
        try
        {
            new XmlLayoutSerializer(_dock).Serialize(_file);
        }
        catch (IOException)
        {
            // Not worth bothering anyone about on the way out; the default layout comes back next time.
        }
    }

    // Layouts from older versions (and the old Plan / Fly ones) are never read again.
    private void DeleteOldLayouts()
    {
        try
        {
            var folder = Path.GetDirectoryName(_file)!;
            var old = Directory.EnumerateFiles(folder, $"layout-{Workspace.FileName()}.v*.xml")
                .Concat(Directory.EnumerateFiles(folder, "layout-plan.v*.xml"))
                .Concat(Directory.EnumerateFiles(folder, "layout-fly.v*.xml"));
            foreach (var file in old)
                if (!string.Equals(file, _file, StringComparison.OrdinalIgnoreCase)) File.Delete(file);
        }
        catch (IOException)
        {
        }
    }

    private bool TryLoad(string file)
    {
        if (!File.Exists(file)) return false;
        var released = ReleaseViews();
        try
        {
            var serializer = new XmlLayoutSerializer(_dock);
            // Panes that no longer exist are dropped.
            serializer.LayoutSerializationCallback += (_, e) =>
            {
                // Report tabs of their own (report:…) aren't kept between runs.
                if (Panes.Find(e.Model.ContentId) is { } info)
                {
                    e.Content = View(info);
                    // A saved layout keeps the title a pane had then ("Vessels"): show today's.
                    e.Model.Title = info.Title;
                    FollowTitle(e.Model, info);
                }
                else e.Cancel = true;
            };
            serializer.Deserialize(file);
            ReportActiveDocument();
            // Floating windows are placed once they exist; one saved on a screen that isn't there now comes back onto this one.
            _dock.Dispatcher.BeginInvoke(KeepFloatingWindowsOnScreen, System.Windows.Threading.DispatcherPriority.Loaded);
            return true;
        }
        catch (Exception)
        {
            // A layout from another version or a damaged file: the caller falls back to the default, or keeps this one.
            foreach (var (content, view) in released) content.Content = view;
            return false;
        }
    }

    /// <summary>The names of the layouts saved for this workspace, A–Z.</summary>
    public IReadOnlyList<string> NamedLayouts() =>
        Directory.Exists(_namedFolder)
            ? Directory.EnumerateFiles(_namedFolder, "*.xml").Select(f => Path.GetFileNameWithoutExtension(f)!)
                .Order(StringComparer.CurrentCultureIgnoreCase).ToList()
            : [];

    /// <summary>Saves the layout as it is now under <paramref name="name"/> (replacing one of that name).</summary>
    public void SaveAs(string name)
    {
        Directory.CreateDirectory(_namedFolder);
        new XmlLayoutSerializer(_dock).Serialize(NamedFile(name));
    }

    /// <summary>Puts a saved layout in place; false if it couldn't be read (the layout stays as it was).</summary>
    public bool Apply(string name) => TryLoad(NamedFile(name));

    public void Delete(string name)
    {
        var file = NamedFile(name);
        if (File.Exists(file)) File.Delete(file);
    }

    private string NamedFile(string name) => Path.Combine(_namedFolder, SafeName(name) + ".xml");

    /// <summary>A layout name made safe as a file name.</summary>
    public static string SafeName(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        return new string(name.Trim().Select(c => bad.Contains(c) ? '_' : c).ToArray());
    }

    /// <summary>Shows or hides this workspace's floating windows along with it.</summary>
    public void SetFloatingVisible(bool visible)
    {
        foreach (var window in _dock.FloatingWindows)
        {
            if (visible && window.Model is ILayoutElement { } model && !HasVisibleContent(model)) continue;
            window.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
        }
    }

    private static bool HasVisibleContent(ILayoutElement model) =>
        model is ILayoutContainer container && container.Descendents().OfType<LayoutContent>().Any(c => c is not LayoutAnchorable { IsHidden: true });

    // A floating window whose middle isn't on any screen now (saved with a second monitor that's gone) moves onto the
    // main screen's working area, keeping its size where it fits.
    private void KeepFloatingWindowsOnScreen()
    {
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var work = SystemParameters.WorkArea;
        foreach (var window in _dock.FloatingWindows)
        {
            var middle = new Point(window.Left + window.Width / 2, window.Top + window.Height / 2);
            if (double.IsNaN(middle.X) || screen.Contains(middle)) continue;
            window.Width = Math.Min(window.Width, work.Width);
            window.Height = Math.Min(window.Height, work.Height);
            window.Left = work.Left + (work.Width - window.Width) / 2;
            window.Top = work.Top + (work.Height - window.Height) / 2;
        }
    }

    /// <summary>The designed default arrangement for this workspace.</summary>
    public void Reset()
    {
        var panel = new LayoutPanel { Orientation = Orientation.Horizontal };
        var root = new LayoutRoot { RootPanel = panel }; // replaces the empty document pane a new root starts with

        ReleaseViews();
        switch (Workspace)
        {
            case Workspace.MissionControl:
                panel.Children.Add(SideColumn(320, [Panes.Programs], [Panes.Vessels, Panes.Crew, Panes.Locations]));
                panel.Children.Add(Documents(Panes.Overview, Panes.Vessel, Panes.KerbinResources, Panes.Dispatcher, Panes.Astronaut, Panes.Location, Panes.RelayGroups, Panes.Asteroids, Panes.Survey, Panes.Science, Panes.FlightReport, Panes.FlightCompare));
                panel.Children.Add(SideColumn(320, [Panes.FlightLog], [Panes.Windows]));
                break;
            case Workspace.Engineering:
                panel.Children.Add(SideColumn(320, [Panes.Designs], [Panes.Rocket, Panes.Parts]));
                panel.Children.Add(Documents(Panes.Design, Panes.Engineering, Panes.TechTree));
                panel.Children.Add(SideColumn(320, [Panes.Part]));
                break;
            case Workspace.MissionPlanning:
                panel.Children.Add(SideColumn(320, [Panes.Mission, Panes.Missions], [Panes.Locations, Panes.Vessels]));
                panel.Children.Add(Documents(Panes.Legs, Panes.DvMap, Panes.Transfer, Panes.Rendezvous, Panes.Resonant, Panes.Aerobraking));
                panel.Children.Add(SideColumn(300, [Panes.Rocket], [Panes.Notes, Panes.Windows]));
                break;
            default:
                panel.Children.Add(SideColumn(320, [Panes.Flights], [Panes.Vessels]));
                panel.Children.Add(Documents(Panes.Flight));
                panel.Children.Add(SideColumn(340, [Panes.FromHere], [Panes.Windows]));
                break;
        }
        _dock.Layout = root;
        ReportActiveDocument();
    }

    // The kept views are reused by the next layout: take them out of the current one first, so none is still another
    // pane's child when the new layout puts it in place.
    private List<(LayoutContent Content, object View)> ReleaseViews()
    {
        var released = new List<(LayoutContent, object)>();
        if (_dock.Layout is not { } layout) return released;
        foreach (var content in layout.Descendents().OfType<LayoutContent>().Concat(layout.Hidden).Distinct().ToList())
        {
            if (content.Content is not { } view) continue;
            released.Add((content, view));
            content.Content = null;
        }
        return released;
    }

    /// <summary>Whether the pane is open in this layout (not closed).</summary>
    public bool IsOpen(string id) =>
        _dock.Layout.Descendents().OfType<LayoutContent>().Any(c => c.ContentId == id && c is not LayoutAnchorable { IsHidden: true });

    /// <summary>Brings a pane into view, opening it (or reopening a closed/hidden one) if needed.</summary>
    /// <param name="activate">Also move keyboard focus to it; false just makes it the visible tab.</param>
    public void Show(string id, bool activate = true)
    {
        if (Panes.Find(id) is not { } info) return;
        var content = _dock.Layout.Descendents().OfType<LayoutContent>().FirstOrDefault(c => c.ContentId == id)
                      ?? _dock.Layout.Hidden.FirstOrDefault(c => c.ContentId == id);

        if (content is LayoutAnchorable { IsHidden: true } hidden) hidden.Show();
        else if (content is null) content = Open(info);

        content.IsSelected = true;
        if (activate) content.IsActive = true;
    }

    private LayoutContent Open(PaneInfo info)
    {
        if (info.IsDocument)
        {
            var tab = Anchorable(info);
            var pane = _dock.Layout.LastFocusedDocument?.Parent as LayoutDocumentPane
                       ?? _dock.Layout.Descendents().OfType<LayoutDocumentPane>().FirstOrDefault();
            if (pane is null)
            {
                pane = new LayoutDocumentPane();
                _dock.Layout.RootPanel.Children.Add(pane);
            }
            pane.Children.Add(tab);
            return tab;
        }

        var anchorable = Anchorable(info);
        if (info.OpensBeside is { } beside &&
            _dock.Layout.Descendents().OfType<LayoutAnchorable>().FirstOrDefault(c => c.ContentId == beside && !c.IsHidden)?.Parent is LayoutAnchorablePane next)
        {
            next.Children.Add(anchorable);
            return anchorable;
        }
        anchorable.AddToLayout(_dock, info.OpensOnRight ? AnchorableShowStrategy.Right : AnchorableShowStrategy.Left);
        return anchorable;
    }

    private LayoutAnchorablePaneGroup SideColumn(double width, params string[][] panes)
    {
        var group = new LayoutAnchorablePaneGroup { Orientation = Orientation.Vertical, DockWidth = new GridLength(width) };
        foreach (var ids in panes)
        {
            var pane = new LayoutAnchorablePane();
            foreach (var id in ids) pane.Children.Add(Anchorable(Panes.Find(id)!));
            group.Children.Add(pane);
        }
        return group;
    }

    private LayoutDocumentPaneGroup Documents(params string[] ids)
    {
        var pane = new LayoutDocumentPane();
        foreach (var id in ids) pane.Children.Add(Anchorable(Panes.Find(id)!));
        return new LayoutDocumentPaneGroup(pane);
    }

    // Every pane is an anchorable, even the ones that start in the middle: AvalonDock only lets documents move around the
    // middle, while an anchorable can dock on any side, tab with anything, or sit in the middle as a tab. Closing one
    // hides it, so View brings it back where it was.
    private LayoutAnchorable Anchorable(PaneInfo info)
    {
        var anchorable = new LayoutAnchorable { ContentId = info.Id, Title = info.Title, Content = View(info), CanClose = false, CanHide = true };
        FollowTitle(anchorable, info);
        return anchorable;
    }

    // A pane whose title follows its view model ("KRS-01 Report").
    private void FollowTitle(LayoutContent content, PaneInfo info)
    {
        if (info.TitlePath is not { } path) return;
        BindingOperations.SetBinding(content, LayoutContent.TitleProperty, new Binding(path) { Source = View(info).DataContext, FallbackValue = info.Title });
    }

    /// <summary>
    /// Opens a report in a tab of its own (docs/VESSELS.md "Reports"), beside the Report tab if it's open, or brings it
    /// forward if it's open already. Closing the tab lets it go. <paramref name="inPlace"/>: it's the report the Report tab
    /// shows, so the new tab takes the Report tab's place and the Report tab steps aside until the next pick.
    /// </summary>
    public void ShowReport(ViewModels.ReportDocument doc, Action<ViewModels.ReportDocument> closed, bool inPlace = false)
    {
        var report = _dock.Layout.Descendents().OfType<LayoutAnchorable>().FirstOrDefault(c => c.ContentId == Panes.Vessel && !c.IsHidden);
        var id = "report:" + doc.Key;
        if (_dock.Layout.Descendents().OfType<LayoutContent>().FirstOrDefault(c => c.ContentId == id) is not { } content)
        {
            var tab = new LayoutAnchorable
            {
                ContentId = id, Content = new VesselsView { DataContext = doc }, CanClose = true, CanHide = false,
            };
            BindingOperations.SetBinding(tab, LayoutContent.TitleProperty, new Binding(nameof(doc.Title)) { Source = doc });
            tab.Closed += (_, _) => closed(doc);
            var pane = _dock.Layout.Descendents().OfType<LayoutContent>().FirstOrDefault(c => c.ContentId == Panes.Vessel && c.Parent is LayoutDocumentPane or LayoutAnchorablePane)?.Parent as ILayoutPane
                       ?? _dock.Layout.LastFocusedDocument?.Parent as ILayoutPane
                       ?? _dock.Layout.Descendents().OfType<LayoutDocumentPane>().FirstOrDefault();
            // In the Report tab's place, or after it.
            var at = report?.Parent is ILayoutPane parent && parent == pane ? parent.Children.ToList().IndexOf(report) + (inPlace ? 0 : 1) : -1;
            switch (pane)
            {
                case LayoutDocumentPane documents when at >= 0: documents.Children.Insert(at, tab); break;
                case LayoutAnchorablePane anchorables when at >= 0: anchorables.Children.Insert(at, tab); break;
                case LayoutDocumentPane documents: documents.Children.Add(tab); break;
                case LayoutAnchorablePane anchorables: anchorables.Children.Add(tab); break;
                default:
                    var fresh = new LayoutDocumentPane(tab);
                    _dock.Layout.RootPanel.Children.Add(fresh);
                    break;
            }
            content = tab;
        }
        content.IsSelected = true;
        content.IsActive = true;
        if (inPlace && report is not null) report.Hide();
    }

    // One view per pane per workspace, kept for the life of the window so closing and reopening a pane keeps its scroll
    // position etc. A pane open in two workspaces has a view in each, both on the same view model.
    private FrameworkElement View(PaneInfo info)
    {
        if (!_views.TryGetValue(info.Id, out var view)) _views[info.Id] = view = info.Create(_viewModel);
        return view;
    }
}
