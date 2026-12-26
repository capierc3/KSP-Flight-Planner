#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace KspFlightPlanner.Traffic
{
    /// <summary>Which engines a ship's Δv and burns are counted with. No KSP here, so the tests build it too. docs/MATH.md §10.2.</summary>
    internal static class EngineChoice
    {
        /// <summary>
        /// Is this engine module the one that runs, on a part that switches between two modes (one module each)? A module
        /// that is neither mode always counts.
        /// </summary>
        internal static bool InMode(string engineId, string primaryId, string secondaryId, bool runningPrimary) =>
            engineId == (runningPrimary ? primaryId : secondaryId) || (engineId != primaryId && engineId != secondaryId);

        /// <summary>
        /// The kind burnt with, of those with fuel: the lit ones come first (a docked lander's engine that's off isn't what
        /// the ship flies on, however strong), then the most thrust. Null with none.
        /// </summary>
        internal static T Best<T>(IEnumerable<T> kinds, Func<T, bool> lit, Func<T, double> thrust) where T : class =>
            kinds.OrderByDescending(lit).ThenByDescending(thrust).FirstOrDefault();
    }
}
