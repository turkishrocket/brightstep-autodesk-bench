using System;
using System.Collections.Generic;
using System.Linq;

namespace DeedPlotter.Core
{
    public enum CallKind { Line, Curve }

    /// <summary>
    /// One call of the deed. Lengths are in the call's own Unit (as written); Azimuth is degrees from north, clockwise
    /// (for a curve it is the chord bearing). A null value = not given. Status is OK only when nothing needs checking.
    /// </summary>
    public sealed class Call
    {
        public CallKind Kind;
        public double? Azimuth;
        public double? Distance;
        public DistUnit Unit;
        public double? Radius, Arc, DeltaDeg, Chord;
        /// <summary>Curve direction: true = to the right (clockwise), false = left, null = not given.</summary>
        public bool? Right;
        /// <summary>A tie call before the point of beginning: listed, never drawn.</summary>
        public bool Tie;
        public string EndWords = "";
        public string Source = "";
        public int SourceIndex, SourceLength;
        /// <summary>Notes the parser left (unused numbers, a unit it assumed...). An edit of the row clears them.</summary>
        public List<string> ParserNotes = new List<string>();
        /// <summary>Notes from the geometry (assumed tangent, values disagree...). Filled by Plotter.</summary>
        public List<string> GeometryNotes = new List<string>();

        public IEnumerable<string> Checks => ParserNotes.Concat(GeometryNotes).Concat(ValueChecks());
        public bool IsOk => !Checks.Any();
        public string Status => IsOk ? "OK" : "Check";
        public string CheckText => string.Join("; ", Checks.Distinct());

        /// <summary>Checks that follow from the values alone (always recomputed).</summary>
        public IEnumerable<string> ValueChecks()
        {
            if (Tie) { yield return "tie to the point of beginning: not drawn"; yield break; }
            if (Unit == DistUnit.None) yield return "no unit";
            if (Kind == CallKind.Line)
            {
                if (Azimuth == null) yield return "no bearing";
                if (Distance == null) yield return "no distance";
                else if (Distance.Value <= 0) yield return "distance must be more than 0";
            }
            else
            {
                if (Right == null) yield return "curve direction (left or right) not given";
                int n = new[] { Radius, Arc, DeltaDeg, Chord }.Count(v => v != null);
                if (n < 2) yield return "a curve needs two of radius, arc, delta and chord";
            }
        }

        public Call Clone()
        {
            var c = (Call)MemberwiseClone();
            c.ParserNotes = new List<string>(ParserNotes);
            c.GeometryNotes = new List<string>(GeometryNotes);
            return c;
        }
    }

    public sealed class ParseResult
    {
        public List<Call> Calls = new List<Call>();
        /// <summary>Text the parser did not use (shown under "Left out", never dropped).</summary>
        public List<string> LeftOut = new List<string>();
        public double? DeedAreaSqFt;
        public string DeedAreaText;
        public DistUnit DefaultUnit = DistUnit.Feet;
        public int CheckCount => Calls.Count(c => !c.IsOk);
    }
}
