using KspFlightPlanner.App.ViewModels;
using KspFlightPlanner.Core;

namespace KspFlightPlanner.App.Views;

/// <summary>Small helpers for the Ctrl+K palette's list.</summary>
public static class PaletteText
{
    public static string State(MissionState state) => MissionStateChoice.TextOf(state);

    /// <summary>Every item in a tree, depth first.</summary>
    public static IEnumerable<T> Walk<T>(IEnumerable<T> roots, Func<T, IEnumerable<T>> children)
    {
        foreach (var root in roots)
        {
            yield return root;
            foreach (var child in Walk(children(root), children)) yield return child;
        }
    }
}
