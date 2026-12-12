using System.Windows.Media;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>A program or mission with a flag the shared flag box (Views/FlagBox) shows and edits.</summary>
public interface IFlagOwner
{
    /// <summary>The flag to show, or null for none.</summary>
    ImageSource? FlagImage { get; }

    bool HasFlag { get; }

    /// <summary>The flag as a 256 × 160 PNG, or null.</summary>
    byte[]? FlagPng { get; }

    /// <summary>Sets the flag (a 256 × 160 PNG) or, with null, clears it.</summary>
    void SetFlag(byte[]? png);

    /// <summary>The file name the flag gets in KSP (the program's code, the mission's number…), without ".png".</summary>
    string FlagFileName { get; }

    /// <summary>The KSP folder, to send the flag to; null when not set.</summary>
    string? KspInstallPath { get; }
}
