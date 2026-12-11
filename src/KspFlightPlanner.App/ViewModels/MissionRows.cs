using System.Collections.ObjectModel;
using System.Globalization;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>A rocket phase in the mission builder.</summary>
public sealed class PhaseViewModel : ObservableObject
{
    private static readonly string[] Palette =
        ["#4FC3F7", "#FFB74D", "#81C784", "#BA68C8", "#E57373", "#FFD54F", "#4DB6AC", "#9575CD"];

    private readonly Action _changed;
    private string _name;
    private double _marginPercent;
    private double _extraDv;

    public PhaseViewModel(PhaseDefinition definition, int colorIndex, Action changed)
    {
        _name = definition.Name;
        _marginPercent = definition.MarginPercent;
        _extraDv = definition.ExtraDv;
        Color = Palette[colorIndex % Palette.Length];
        _changed = changed;
    }

    public string Name
    {
        get => _name;
        set { if (SetProperty(ref _name, value)) _changed(); }
    }

    public double MarginPercent
    {
        get => _marginPercent;
        set { if (SetProperty(ref _marginPercent, Math.Max(0, value))) _changed(); }
    }

    /// <summary>Fixed extra Δv on top of the percentage margin (e.g. landing wiggle room).</summary>
    public double ExtraDv
    {
        get => _extraDv;
        set { if (SetProperty(ref _extraDv, Math.Max(0, value))) _changed(); }
    }

    public string Color { get; }

    // Set by the mission after each recalculation.
    public double RequiredDv { get; private set; }
    public double MarginDv { get; private set; }
    public double TotalDv => RequiredDv + MarginDv;
    public string RequiredText => Format.Speed0(RequiredDv);
    public string MarginText => "+" + Format.Speed0(MarginDv);
    public string TotalText => Format.Speed0(TotalDv);

    /// <summary>Rocket diagram size: height ∝ Δv share, width narrows for upper phases.</summary>
    public double BarHeight { get; private set; }
    public double BarWidth { get; private set; }

    public PhaseDefinition ToDefinition() => new(Name, MarginPercent, ExtraDv);

    /// <param name="scaleTotal">Δv that fills the full diagram height: the mission total, or the design's if larger.</param>
    /// <param name="sideBySide">A design is shown next to the phases, so the bars are narrower.</param>
    internal void Update(PhaseSummary summary, int index, int count, double scaleTotal, bool sideBySide)
    {
        RequiredDv = summary.RequiredDv;
        MarginDv = summary.MarginDv;
        BarHeight = sideBySide ? RocketDiagram.Height(TotalDv, scaleTotal)
            : 48 + 300 * (scaleTotal > 0 ? TotalDv / scaleTotal : 1.0 / count);
        BarWidth = sideBySide ? 104 : Math.Max(90, 190 - index * 26);
        foreach (var p in new[] { nameof(RequiredDv), nameof(MarginDv), nameof(TotalDv), nameof(RequiredText),
                     nameof(MarginText), nameof(TotalText), nameof(BarHeight), nameof(BarWidth) })
            OnPropertyChanged(p);
    }
}

/// <summary>Sizes for the rocket diagram when a design is compared: both columns share one Δv scale.</summary>
internal static class RocketDiagram
{
    public static double Height(double deltaV, double scaleTotal) => 30 + 200 * (scaleTotal > 0 ? deltaV / scaleTotal : 0);
}

/// <summary>A stage of the chosen design in the rocket diagram, coloured like the phase it mostly burns for.</summary>
public sealed record StageBlock(string Label, string DeltaVText, string Color, double BarHeight, string ToolTip);

/// <summary>One row of the design check: a phase, what it needs and how well the stages cover it.</summary>
public sealed record PhaseCheckRow(string Name, string Color, string Needed, string Detail, Coverage Status)
{
    public string Mark => Status switch { Coverage.Comfortable => "✓", Coverage.InsideMargin => "✓", _ => "✗" };
}

/// <summary>One landing or lift-off on the route with the TWR of the stage firing then.</summary>
public sealed record SurfaceRow(string Title, string Detail, string Twr, TwrRating Rating)
{
    public string Mark => Rating switch { TwrRating.Good => "✓", TwrRating.Low => "✓", _ => "✗" };
}

/// <summary>An entry in the stop picker: a place on the Δv map, by node key.</summary>
public sealed record StopChoice(string Key, string Text)
{
    public override string ToString() => Text;
}

/// <summary>A quick pick for a number box (an orbit's altitude or inclination); <see cref="Custom"/> stands for any typed value.</summary>
public sealed record ValuePreset(string Text, double? Value)
{
    public static readonly ValuePreset Custom = new("Custom", null);
    public override string ToString() => Text;
}

/// <summary>
/// An entry in the design picker: a saved design, or a craft in flight (<see cref="Vessel"/>, checked with what's in
/// its tanks now). Both null for "no design".
/// </summary>
public sealed record DesignChoice(DesignEntry? Design, string Title)
{
    /// <summary>A craft in flight (a shuttle docked at a station, say) rather than a saved design.</summary>
    public SavedVessel? Vessel { get; init; }

    /// <summary>The craft's parts, fuel and engines as the save last recorded them.</summary>
    public VesselReport? VesselReport { get; init; }

    /// <summary>What the check runs on: the design's stages, or the craft as one stage.</summary>
    public DesignReport? Report { get; init; }

    public bool IsNone => Design is null && Vessel is null;

    public string Path => Vessel is { } v ? "vessel:" + v.Id : Design?.File.Path ?? "";
    public override string ToString() => Title;
}
