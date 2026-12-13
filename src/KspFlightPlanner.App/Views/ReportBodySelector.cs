using System.Windows;
using System.Windows.Controls;
using KspFlightPlanner.App.ViewModels;

namespace KspFlightPlanner.App.Views;

/// <summary>
/// Picks a vessel report's body by its kind (docs/VESSELS.md "Reports"): the template "{kind}ReportBody" if there is one,
/// "SimpleReportBody" for debris, flags, kerbals and experiments, else "CraftReportBody". A new kind of report is a new
/// template with that key; nothing else changes.
/// </summary>
public sealed class ReportBodySelector : DataTemplateSelector
{
    public override DataTemplate? SelectTemplate(object item, DependencyObject container)
    {
        if (item is not VesselDetailViewModel report || container is not FrameworkElement element) return null;
        var kind = report.ReportKind;
        return element.TryFindResource($"{kind}ReportBody") as DataTemplate
               ?? (kind is "Debris" or "Flag" or "Kerbal" or "Experiment" ? element.TryFindResource("SimpleReportBody") as DataTemplate : null)
               ?? element.TryFindResource("CraftReportBody") as DataTemplate;
    }
}
